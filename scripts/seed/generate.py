#!/usr/bin/env python3
"""Generate RAG seed SQL (authdb, userdb, postdb), cleanup SQL and labeled eval queries.

Usage: python3 scripts/seed/generate.py
Inputs : scripts/seed/corpus/posts_*.json, scripts/seed/queries.json,
         scripts/seed/corpus/image_pool.json (optional, from upload_images.py),
         Backend/SearchService/DTOs/SearchEvalSeedQueries.cs
Outputs: Backend/DbSeeder/rag/*.sql and Backend/DbSeeder/rag/eval-labeled.json
"""

import glob
import json
import random
import re
import sys
import unicodedata
import uuid
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SEED_DIR = Path(__file__).resolve().parent
OUT_DIR = ROOT / "Backend" / "DbSeeder" / "rag"
EVAL_CS = ROOT / "Backend" / "SearchService" / "DTOs" / "SearchEvalSeedQueries.cs"

NAMESPACE = uuid.UUID("6f1d3c2a-5b7e-4c1d-9a8f-2e4b6c8d0a1f")
EMAIL_DOMAIN = "seed.uitvibes.local"
# Same BCrypt hash as AuthDbSeeder.sql, password "123456".
PASSWORD_HASH = "$2a$11$uwzYPjXFIh4sAzh.O02MLuwccUgxgbJXvpxe/35IxlrimpZdl5hyC"
USER_COUNT = 60
IMAGE_RATIO = 0.4
RNG_SEED = 20261213

LAST_NAMES = ["Nguyễn", "Trần", "Lê", "Phạm", "Hoàng", "Huỳnh", "Phan", "Vũ", "Võ", "Đặng", "Bùi", "Đỗ", "Hồ", "Ngô", "Dương", "Lý"]
MIDDLE_NAMES = ["Văn", "Thị", "Minh", "Hoàng", "Ngọc", "Thanh", "Quốc", "Gia", "Bảo", "Thu", "Đức", "Phương"]
FIRST_NAMES = ["An", "Bình", "Châu", "Dũng", "Duy", "Giang", "Hà", "Hải", "Hân", "Hiếu", "Hòa", "Huy", "Khang", "Khoa",
               "Lam", "Linh", "Long", "Mai", "Minh", "My", "Nam", "Ngân", "Nhi", "Phát", "Phúc", "Quân", "Quỳnh", "Sơn",
               "Tâm", "Thảo", "Thắng", "Trâm", "Trí", "Trung", "Tú", "Tuấn", "Uyên", "Vy", "Yến", "Khôi"]
MAJORS = ["Khoa học máy tính", "Kỹ thuật phần mềm", "Hệ thống thông tin", "Mạng máy tính", "An toàn thông tin",
          "Khoa học dữ liệu", "Trí tuệ nhân tạo", "Thương mại điện tử"]
BIOS = ["Sinh viên {major} K{k}. Thích code và cà phê.", "{major} K{k} | mê mèo, mê đồ ăn", "K{k} {major}, đang tìm chỗ thực tập.",
        "Chỉ là một sinh viên {major} bình thường.", "{major} K{k} ✨ chia sẻ kinh nghiệm học tập", None, None]
LOCATIONS = ["Thủ Đức, TP.HCM", "Dĩ An, Bình Dương", "Quận 9, TP.HCM", "Linh Trung, Thủ Đức", "Bình Thạnh, TP.HCM", None]

COMMENTS_TARGETED = ["Cảm ơn bạn, thông tin hữu ích quá!", "Lưu lại liền 📌", "Đúng cái mình đang cần, thanks nha",
                     "Cho mình hỏi thêm chút được không?", "Năm ngoái mình cũng làm vậy, chuẩn luôn", "Share cho cả lớp rồi",
                     "Thông tin này còn đúng không mọi người?", "Hay quá, mong có thêm bài như này", "cam on ban nhieu",
                     "Mình bổ sung: nhớ mang thẻ sinh viên theo nha", "Hôm qua mình mới đi hỏi, đúng như bạn nói",
                     "Ủa vậy hả, giờ mới biết 😮", "Tag mấy đứa bạn vào đọc nè", "Có ai đi chung không?"]
COMMENTS_GENERIC = ["Đẹp quá!", "Haha đúng vậy luôn 😂", "Ghen tị ghê", "Cho mình xin địa chỉ với", "Thương quá trời",
                    "Lần sau rủ mình với", "Chuẩn không cần chỉnh", "😍😍😍", "Ủa sao giống mình vậy", "Nhìn ngon thế",
                    "Cố lên bạn ơi!", "Tuyệt vời", "Nhớ quá đi", "hay ghe", "Like mạnh 👍", "Mình cũng vậy nè"]


def uid(kind, key):
    return str(uuid.uuid5(NAMESPACE, f"{kind}:{key}"))


def sql_str(value):
    if value is None:
        return "NULL"
    return "'" + str(value).replace("'", "''") + "'"


def ascii_slug(text):
    text = text.replace("đ", "d").replace("Đ", "D")
    text = unicodedata.normalize("NFKD", text).encode("ascii", "ignore").decode()
    return re.sub(r"[^a-z0-9]", "", text.lower())


def ago(days, minutes=0):
    return f"NOW() - INTERVAL '{days} days {minutes} minutes'"


def load_eval_queries():
    text = EVAL_CS.read_text(encoding="utf-8")
    return [(q, c) for q, c in re.findall(r'New\("((?:[^"\\]|\\.)*)",\s*"([^"]+)"\)', text)]


def load_corpus():
    posts = []
    for path in sorted(glob.glob(str(SEED_DIR / "corpus" / "posts_*.json"))):
        name = Path(path).stem
        kind = "distractor" if "distractor" in name else "everyday" if "everyday" in name else "target"
        for idx, item in enumerate(json.loads(Path(path).read_text(encoding="utf-8"))):
            posts.append({**item, "key": f"{name}:{idx}", "kind": kind})
    return posts


def load_image_pool():
    path = SEED_DIR / "corpus" / "image_pool.json"
    if not path.exists():
        print("! image_pool.json not found: posts and avatars are generated without images", file=sys.stderr)
        return []
    return json.loads(path.read_text(encoding="utf-8"))


def build_users(rng, pool):
    users, used = [], set()
    while len(users) < USER_COUNT:
        last, middle, first = rng.choice(LAST_NAMES), rng.choice(MIDDLE_NAMES), rng.choice(FIRST_NAMES)
        base = f"{ascii_slug(first)}.{ascii_slug(last)}{ascii_slug(middle)[:1]}"
        username = base if base not in used else f"{base}{len(users)}"
        if username in used:
            continue
        used.add(username)
        i = len(users)
        k = rng.choice([18, 19, 20, 21])
        major = rng.choice(MAJORS)
        bio = rng.choice(BIOS)
        avatar = rng.choice(pool) if pool and rng.random() < 0.75 else None
        users.append({
            "id": uid("user", i), "profile_id": uid("profile", i), "username": username,
            "email": f"{username}@{EMAIL_DOMAIN}", "full_name": f"{last} {middle} {first}",
            "display_name": f"{first} {last}" if rng.random() < 0.5 else username,
            "bio": bio.format(major=major, k=k) if bio else None,
            "gender": "Female" if middle in ("Thị", "Ngọc", "Thu", "Phương") else rng.choice(["Male", "Female", "Other"]),
            "dob": f"{1982 + k}-{rng.randint(1, 12):02d}-{rng.randint(1, 28):02d}",
            "location": rng.choice(LOCATIONS), "avatar": avatar, "days": rng.randint(120, 400),
        })
    return users


def build_posts(rng, corpus, users, pool):
    posts = []
    for p in corpus:
        author = rng.choice(users)
        days = rng.randint(1, 90)
        tags = []
        for t in p.get("t", []):
            slug = ascii_slug(t)
            if slug and slug not in tags:
                tags.append(slug)
        content = p["c"]
        if tags and rng.random() < 0.8:
            content = content + "\n" + " ".join(f"#{t}" for t in tags)
        media = []
        if pool and rng.random() < IMAGE_RATIO:
            for order, img in enumerate(rng.sample(pool, 2 if rng.random() < 0.2 else 1)):
                media.append({**img, "order": order})
        posts.append({
            "id": uid("post", p["key"]), "key": p["key"], "kind": p["kind"], "intents": p["i"],
            "author": author, "content": content, "tags": tags, "media": media,
            "days": days, "minutes": rng.randint(0, 1439), "views": rng.randint(5, 900),
        })
    return posts


def build_interactions(rng, posts, users):
    likes, comments = [], []
    for post in posts:
        others = [u for u in users if u["id"] != post["author"]["id"]]
        max_likes = 40 if post["kind"] == "target" else 25
        for u in rng.sample(others, rng.randint(0, max_likes)):
            likes.append((uid("like", f"{post['key']}:{u['username']}"), post["id"], u["id"], post["days"]))
        pool = COMMENTS_TARGETED if post["kind"] == "target" else COMMENTS_GENERIC
        for n in range(rng.choice([0, 0, 1, 1, 2, 3, 4])):
            u = rng.choice(others)
            comments.append((uid("comment", f"{post['key']}:{n}"), post["id"], u["id"], rng.choice(pool),
                             max(post["days"] - rng.randint(0, 2), 0), rng.randint(0, 1439)))
    follows = set()
    for u in users:
        for v in rng.sample([x for x in users if x["id"] != u["id"]], rng.randint(4, 15)):
            follows.add((u["id"], v["id"]))
    return likes, comments, sorted(follows)


def values_block(rows):
    return ",\n".join("(" + ", ".join(r) + ")" for r in rows)


def write_auth(users):
    rows = [[sql_str(u["id"]), sql_str(u["email"]), sql_str(u["username"]), sql_str(PASSWORD_HASH), ago(u["days"]),
             "true", "false", "true", "0", "0"] for u in users]
    return f"""-- RAG seed: AuthDb. Generated by scripts/seed/generate.py, do not edit by hand.
-- Password for every seed account: 123456
BEGIN;
INSERT INTO "Users" ("Id", "Email", "Username", "PasswordHash", "CreatedAt", "IsActive", "IsBanned", "IsVerified", "Role", "OtpResendCount")
VALUES
{values_block(rows)}
ON CONFLICT ("Id") DO NOTHING;
COMMIT;
"""


def write_user(users, follows):
    profiles = [[sql_str(u["profile_id"]), sql_str(u["id"]), sql_str(u["display_name"]), sql_str(u["full_name"]),
                 sql_str(u["bio"]), sql_str(u["gender"]), sql_str(u["avatar"]["url"] if u["avatar"] else None),
                 sql_str(u["avatar"]["publicId"] if u["avatar"] else None), sql_str(u["dob"] + " 00:00:00"),
                 sql_str(u["location"]), "0", "0", ago(u["days"]), ago(u["days"]), "false"] for u in users]
    follow_rows = [[sql_str(uid("follow", f"{a}:{b}")), sql_str(a), sql_str(b), ago(30)] for a, b in follows]
    ids = ", ".join(sql_str(u["id"]) for u in users)
    return f"""-- RAG seed: UserDb. Generated by scripts/seed/generate.py, do not edit by hand.
BEGIN;
INSERT INTO "UserProfiles" ("Id", "UserId", "DisplayName", "FullName", "Bio", "Gender", "AvatarUrl", "AvatarPublicId", "DateOfBirth", "Location", "FollowersCount", "FollowingCount", "CreatedAt", "UpdatedAt", "IsBanned")
VALUES
{values_block(profiles)}
ON CONFLICT ("UserId") DO NOTHING;

INSERT INTO "Follows" ("Id", "FollowerId", "FollowingId", "CreatedAt")
VALUES
{values_block(follow_rows)}
ON CONFLICT ("FollowerId", "FollowingId") DO NOTHING;

UPDATE "UserProfiles" p
SET "FollowersCount" = (SELECT COUNT(*) FROM "Follows" f WHERE f."FollowingId" = p."UserId"),
    "FollowingCount" = (SELECT COUNT(*) FROM "Follows" f WHERE f."FollowerId" = p."UserId"),
    "UpdatedAt" = NOW()
WHERE p."UserId" IN ({ids});
COMMIT;
"""


def write_post(posts, likes, comments):
    post_rows, media_rows, tag_rows, post_tag_rows = [], [], {}, []
    for p in posts:
        ts = ago(p["days"], p["minutes"])
        post_rows.append([sql_str(p["id"]), sql_str(p["author"]["id"]), sql_str(p["content"]), "0", "NULL", "0",
                          "0", "0", "0", str(p["views"]), "false", "0", ts, ts, "1", ts])
        for m in p["media"]:
            media_rows.append([sql_str(uid("media", f"{p['key']}:{m['order']}")), sql_str(p["id"]), sql_str(m["url"]),
                               sql_str(m["publicId"]), "0", str(m["order"]), "NULL",
                               str(m.get("width") or "NULL"), str(m.get("height") or "NULL"), ts])
        for t in p["tags"]:
            tag_rows.setdefault(t, [sql_str(uid("hashtag", t)), sql_str(t), sql_str(t), "0", ts, ts])
            post_tag_rows.append([sql_str(p["id"]), sql_str(t), ts])
    like_rows = [[sql_str(i), sql_str(pid), sql_str(u), ago(max(d - 1, 0))] for i, pid, u, d in likes]
    comment_rows = [[sql_str(i), sql_str(pid), sql_str(u), sql_str(c), "NULL", "0", "0", "false", ago(d, m), ago(d, m), "1", ago(d, m)]
                    for i, pid, u, c, d, m in comments]
    post_ids = ", ".join(sql_str(p["id"]) for p in posts)
    tag_names = ", ".join(sql_str(t) for t in tag_rows)
    media_sql = f"""INSERT INTO "PostMedia" ("Id", "PostId", "Url", "PublicId", "Type", "DisplayOrder", "ThumbnailUrl", "Width", "Height", "CreatedAt")
VALUES
{values_block(media_rows)}
ON CONFLICT ("Id") DO NOTHING;
""" if media_rows else "-- No image pool: PostMedia skipped.\n"
    return f"""-- RAG seed: PostDb. Generated by scripts/seed/generate.py, do not edit by hand.
-- Posts are inserted as ModerationStatus = 1 (Approved) so SearchService indexes them.
-- Raw SQL bypasses the search interceptor: run POST /search/admin/reindex afterwards.
BEGIN;
INSERT INTO "Posts" ("Id", "UserId", "Content", "Visibility", "Location", "PostType", "LikesCount", "CommentsCount", "SharesCount", "ViewsCount", "IsDeleted", "RepostCount", "CreatedAt", "UpdatedAt", "ModerationStatus", "ModeratedAt")
VALUES
{values_block(post_rows)}
ON CONFLICT ("Id") DO NOTHING;

{media_sql}
INSERT INTO "Hashtags" ("Id", "Name", "NormalizedName", "UsageCount", "CreatedAt", "LastUsedAt")
VALUES
{values_block(tag_rows.values())}
ON CONFLICT ("NormalizedName") DO NOTHING;

INSERT INTO "PostHashtags" ("PostId", "HashtagId", "CreatedAt")
SELECT v.post_id::uuid, h."Id", v.created_at
FROM (VALUES
{values_block(post_tag_rows)}
) AS v(post_id, tag, created_at)
JOIN "Hashtags" h ON h."NormalizedName" = v.tag
ON CONFLICT ("PostId", "HashtagId") DO NOTHING;

INSERT INTO "Likes" ("Id", "PostId", "UserId", "CreatedAt")
VALUES
{values_block(like_rows)}
ON CONFLICT DO NOTHING;

INSERT INTO "Comments" ("Id", "PostId", "UserId", "Content", "ParentCommentId", "LikesCount", "RepliesCount", "IsDeleted", "CreatedAt", "UpdatedAt", "ModerationStatus", "ModeratedAt")
VALUES
{values_block(comment_rows)}
ON CONFLICT ("Id") DO NOTHING;

UPDATE "Posts" p
SET "LikesCount" = (SELECT COUNT(*) FROM "Likes" l WHERE l."PostId" = p."Id"),
    "CommentsCount" = (SELECT COUNT(*) FROM "Comments" c WHERE c."PostId" = p."Id" AND NOT c."IsDeleted")
WHERE p."Id" IN ({post_ids});

UPDATE "Hashtags" h
SET "UsageCount" = (SELECT COUNT(*) FROM "PostHashtags" ph WHERE ph."HashtagId" = h."Id"),
    "LastUsedAt" = NOW()
WHERE h."NormalizedName" IN ({tag_names});
COMMIT;
"""


def write_cleanup(users, posts):
    user_ids = ", ".join(sql_str(u["id"]) for u in users)
    post_ids = ", ".join(sql_str(p["id"]) for p in posts)
    return {
        "cleanup_auth.sql": f"""-- Removes RAG seed accounts from AuthDb.
BEGIN;
DELETE FROM "RefreshTokens" WHERE "UserId" IN ({user_ids});
DELETE FROM "Users" WHERE "Id" IN ({user_ids});
COMMIT;
""",
        "cleanup_user.sql": f"""-- Removes RAG seed profiles and follows from UserDb.
BEGIN;
DELETE FROM "Follows" WHERE "FollowerId" IN ({user_ids}) OR "FollowingId" IN ({user_ids});
DELETE FROM "UserProfiles" WHERE "UserId" IN ({user_ids});
UPDATE "UserProfiles" p
SET "FollowersCount" = (SELECT COUNT(*) FROM "Follows" f WHERE f."FollowingId" = p."UserId"),
    "FollowingCount" = (SELECT COUNT(*) FROM "Follows" f WHERE f."FollowerId" = p."UserId");
COMMIT;
""",
        "cleanup_post.sql": f"""-- Removes RAG seed posts (and anything attached to them) from PostDb.
-- Afterwards run POST /search/admin/reindex so SearchService drops them too.
BEGIN;
CREATE TEMP TABLE seed_posts(id uuid) ON COMMIT DROP;
INSERT INTO seed_posts VALUES {", ".join(f"({sql_str(p['id'])})" for p in posts)};
DELETE FROM "CommentLikes" WHERE "CommentId" IN (SELECT "Id" FROM "Comments" WHERE "PostId" IN (SELECT id FROM seed_posts));
DELETE FROM "Comments" WHERE "PostId" IN (SELECT id FROM seed_posts) OR "UserId" IN ({user_ids});
DELETE FROM "Likes" WHERE "PostId" IN (SELECT id FROM seed_posts) OR "UserId" IN ({user_ids});
DELETE FROM "Bookmarks" WHERE "PostId" IN (SELECT id FROM seed_posts);
DELETE FROM "PostMentions" WHERE "PostId" IN (SELECT id FROM seed_posts);
DELETE FROM "PostReports" WHERE "PostId" IN (SELECT id FROM seed_posts);
DELETE FROM "PostHashtags" WHERE "PostId" IN (SELECT id FROM seed_posts);
DELETE FROM "PostMedia" WHERE "PostId" IN (SELECT id FROM seed_posts);
DELETE FROM "Posts" WHERE "Id" IN (SELECT id FROM seed_posts);
UPDATE "Hashtags" h SET "UsageCount" = (SELECT COUNT(*) FROM "PostHashtags" ph WHERE ph."HashtagId" = h."Id");
COMMIT;
""",
    }


def write_eval(posts, eval_queries, mapping):
    missing = [q for q, _ in eval_queries if q not in mapping]
    extra = [q for q in mapping if q not in {q for q, _ in eval_queries}]
    if missing or extra:
        sys.exit(f"queries.json out of sync with SearchEvalSeedQueries.cs\nmissing: {missing}\nextra: {extra}")
    by_intent = {}
    for p in posts:
        for i in p["intents"]:
            by_intent.setdefault(i, []).append(p["id"])
    unknown = sorted({i for v in mapping.values() for i in v} - set(by_intent))
    if unknown:
        sys.exit(f"intents without any post: {unknown}")
    result = []
    for q, category in eval_queries:
        ids = sorted({pid for i in mapping[q] for pid in by_intent[i]})
        result.append({"query": q, "category": category, "expectedTargetIds": ids})
    return result


def main():
    rng = random.Random(RNG_SEED)
    pool = load_image_pool()
    corpus = load_corpus()
    users = build_users(rng, pool)
    posts = build_posts(rng, corpus, users, pool)
    likes, comments, follows = build_interactions(rng, posts, users)
    eval_set = write_eval(posts, load_eval_queries(), json.loads((SEED_DIR / "queries.json").read_text(encoding="utf-8")))

    OUT_DIR.mkdir(parents=True, exist_ok=True)
    files = {"01_auth_seed.sql": write_auth(users), "02_user_seed.sql": write_user(users, follows),
             "03_post_seed.sql": write_post(posts, likes, comments), **write_cleanup(users, posts)}
    for name, body in files.items():
        (OUT_DIR / name).write_text(body, encoding="utf-8")
    (OUT_DIR / "eval-labeled.json").write_text(
        json.dumps({"viewerId": users[0]["id"], "limit": 10, "queries": eval_set}, ensure_ascii=False, indent=2),
        encoding="utf-8")

    labeled = sum(1 for q in eval_set if q["expectedTargetIds"])
    print(f"users={len(users)} posts={len(posts)} media={sum(len(p['media']) for p in posts)} "
          f"likes={len(likes)} comments={len(comments)} follows={len(follows)}")
    print(f"eval queries={len(eval_set)} labeled={labeled} unlabeled={len(eval_set) - labeled}")
    print(f"written to {OUT_DIR.relative_to(ROOT)}")


if __name__ == "__main__":
    main()
