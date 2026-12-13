#!/usr/bin/env python3
"""Upload a local folder of images to Cloudinary once and write corpus/image_pool.json.

Usage:
  export CLOUDINARY_CLOUD_NAME=... CLOUDINARY_API_KEY=... CLOUDINARY_API_SECRET=...
  python3 scripts/seed/upload_images.py <folder-with-images>

Images go to the Cloudinary folder "uitvibes/seed" with a public_id derived from the file name,
so running it again skips files that were already uploaded. generate.py then reuses these URLs.
"""

import hashlib
import json
import os
import sys
import time
import urllib.error
import urllib.request
import uuid
from pathlib import Path

FOLDER = "uitvibes/seed"
INCOMING = "c_limit,w_1280,h_1280"
EXTENSIONS = {".jpg", ".jpeg", ".png", ".webp"}
POOL_PATH = Path(__file__).resolve().parent / "corpus" / "image_pool.json"


def sign(params, secret):
    payload = "&".join(f"{k}={params[k]}" for k in sorted(params))
    return hashlib.sha1((payload + secret).encode()).hexdigest()


def multipart(fields, file_path):
    boundary = uuid.uuid4().hex
    body = bytearray()
    for name, value in fields.items():
        body += f"--{boundary}\r\nContent-Disposition: form-data; name=\"{name}\"\r\n\r\n{value}\r\n".encode()
    body += (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{file_path.name}\"\r\n"
             f"Content-Type: application/octet-stream\r\n\r\n").encode()
    body += file_path.read_bytes() + f"\r\n--{boundary}--\r\n".encode()
    return bytes(body), f"multipart/form-data; boundary={boundary}"


def upload(path, cloud, key, secret):
    public_id = path.stem.lower().replace(" ", "_")
    params = {"folder": FOLDER, "public_id": public_id, "overwrite": "false",
              "timestamp": str(int(time.time())), "transformation": INCOMING}
    fields = {**params, "api_key": key, "signature": sign(params, secret)}
    body, content_type = multipart(fields, path)
    req = urllib.request.Request(f"https://api.cloudinary.com/v1_1/{cloud}/image/upload",
                                 data=body, headers={"Content-Type": content_type})
    with urllib.request.urlopen(req, timeout=180) as resp:
        data = json.loads(resp.read())
    return {"url": data["secure_url"], "publicId": data["public_id"],
            "width": data.get("width"), "height": data.get("height")}


def main():
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    try:
        cloud = os.environ["CLOUDINARY_CLOUD_NAME"]
        key = os.environ["CLOUDINARY_API_KEY"]
        secret = os.environ["CLOUDINARY_API_SECRET"]
    except KeyError as missing:
        sys.exit(f"missing environment variable {missing}")

    files = sorted(p for p in Path(sys.argv[1]).iterdir() if p.suffix.lower() in EXTENSIONS)
    if not files:
        sys.exit("no images found")

    pool = json.loads(POOL_PATH.read_text(encoding="utf-8")) if POOL_PATH.exists() else []
    done = {item["publicId"] for item in pool}
    for path in files:
        public_id = f"{FOLDER}/{path.stem.lower().replace(' ', '_')}"
        if public_id in done:
            print(f"skip {path.name}")
            continue
        try:
            pool.append(upload(path, cloud, key, secret))
            done.add(public_id)
            POOL_PATH.write_text(json.dumps(pool, ensure_ascii=False, indent=2), encoding="utf-8")
            print(f"ok   {path.name}")
        except urllib.error.HTTPError as err:
            print(f"fail {path.name}: {err.code} {err.read().decode(errors='replace')}", file=sys.stderr)
        except (urllib.error.URLError, TimeoutError) as err:
            print(f"fail {path.name}: {err}, rerun to retry", file=sys.stderr)

    print(f"{len(pool)} images in {POOL_PATH.name}")


if __name__ == "__main__":
    main()
