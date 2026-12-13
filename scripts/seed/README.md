# RAG seed data

Seeds ~500 Vietnamese UIT-student posts so SearchService (`/search`, `/ask`) and the
105-query eval set can be tested. All facts in the posts are fictional (see `facts.md`).

## Files

| File | Purpose |
|---|---|
| `facts.md` | Fictional fact sheet the posts follow, so `/ask` answers can be checked. |
| `corpus/posts_01..04_*.json` | 246 targeted posts. `i` = intents they answer. |
| `corpus/posts_05_distractors.json` | 100 hard negatives (same keywords, different meaning). |
| `corpus/posts_06_everyday.json` | 154 background posts. |
| `queries.json` | Maps each eval query in `SearchEvalSeedQueries.cs` to intents (`[]` = left unlabeled). |
| `corpus/image_pool.json` | Cloudinary image pool, written by `upload_images.py`. |
| `generate.py` | Builds `Backend/DbSeeder/rag/*.sql` and `eval-labeled.json`. |

## Steps

1. Upload the image pool once (optional, posts work without images):

   ```bash
   export CLOUDINARY_CLOUD_NAME=... CLOUDINARY_API_KEY=... CLOUDINARY_API_SECRET=...
   python3 scripts/seed/upload_images.py ~/Pictures/uitvibes-seed
   ```

2. Generate SQL and labels (deterministic, safe to rerun):

   ```bash
   python3 scripts/seed/generate.py
   ```

3. With AppHost running (migrations applied), load into the Aspire Postgres container:

   ```bash
   PG=$(docker ps --filter name=postgres --format '{{.Names}}' | head -1)
   # Aspire Postgres requires the password even inside the container: `make seed-load` handles it.
   for f in authdb:01_auth userdb:02_user postdb:03_post; do
     docker exec -i $PG sh -c "PGPASSWORD=\"\$POSTGRES_PASSWORD\" psql -U postgres -d ${f%%:*} -v ON_ERROR_STOP=1" \
       < Backend/DbSeeder/rag/${f#*:}_seed.sql
   done
   ```

4. Raw SQL bypasses the search interceptor, so reindex with an admin token
   (`admin@uitvibes.com` / `123456` from `AuthDbSeeder.sql`):

   ```bash
   TOKEN=$(curl -s -X POST http://localhost:5512/auth/auth/login -H 'Content-Type: application/json' \
     -d '{"email":"admin@uitvibes.com","password":"123456"}' | jq -r .accessToken)
   curl -X POST http://localhost:5512/search/admin/reindex -H "Authorization: Bearer $TOKEN"
   curl http://localhost:5512/search/admin/reindex -H "Authorization: Bearer $TOKEN"   # status
   ```

5. Run the eval with labels. The 105 queries take ~6 minutes, longer than the gateway's 100s
   timeout, so call SearchService directly (`make seed-eval` finds its port):

   ```bash
   curl --max-time 900 -X POST http://127.0.0.1:<searchservice-port>/api/search/admin/evaluate \
     -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' \
     -d @Backend/DbSeeder/rag/eval-labeled.json
   ```

## Cleanup

Run `cleanup_auth.sql`, `cleanup_user.sql`, `cleanup_post.sql` against the matching DBs, then reindex
again so SearchService drops stale chunks.

Seed accounts use `@seed.uitvibes.local` emails and password `123456`.
