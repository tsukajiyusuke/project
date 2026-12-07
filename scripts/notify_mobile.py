from __future__ import annotations

import argparse
import mimetypes
import os
import requests

WEBHOOK_URL = os.environ.get("DISCORD_WEBHOOK_URL", "").strip()
MAX_BYTES = 8 * 1024 * 1024


def notify_mobile(message: str, mp4_path: str | None = None, file_paths: list[str] | None = None) -> None:
  if not WEBHOOK_URL or "YOUR_WEBHOOK_URL" in WEBHOOK_URL:
    print("DISCORD_WEBHOOK_URL is not configured; skipping mobile notification.")
    return

  paths: list[str] = []
  if mp4_path:
    paths.append(mp4_path)
  if file_paths:
    paths.extend(file_paths)

  valid_paths = [p for p in paths if p and os.path.isfile(p)]
  if valid_paths:
    total_bytes = sum(os.path.getsize(p) for p in valid_paths)
    if total_bytes <= MAX_BYTES:
      open_fps = []
      try:
        files_payload = {}
        for idx, p in enumerate(valid_paths):
          mime, _ = mimetypes.guess_type(p)
          if not mime:
            mime = "video/mp4" if p.lower().endswith(".mp4") else "application/octet-stream"
          fp = open(p, "rb")
          open_fps.append(fp)
          key = "file" if len(valid_paths) == 1 else f"files[{idx}]"
          files_payload[key] = (os.path.basename(p), fp, mime)
        resp = requests.post(
            WEBHOOK_URL,
            data={"content": message},
            files=files_payload,
            timeout=30,
        )
        resp.raise_for_status()
        return
      finally:
        for fp in open_fps:
          fp.close()
    message = (
        f"{message}\n"
        f"(Attachment skipped: total size {total_bytes} bytes > {MAX_BYTES} bytes)"
    )

  resp = requests.post(WEBHOOK_URL, json={"content": message}, timeout=15)
  resp.raise_for_status()


if __name__ == "__main__":
  parser = argparse.ArgumentParser()
  parser.add_argument("message", nargs="?", default="Step finished: waiting for human approval in T3 Code.")
  parser.add_argument("--mp4", default=None, help="Optional path to preview MP4 generated in this step.")
  parser.add_argument("--file", dest="files", action="append", default=None, help="Optional path(s) to image/file attachments (repeatable).")
  args = parser.parse_args()
  notify_mobile(args.message, args.mp4, args.files)
