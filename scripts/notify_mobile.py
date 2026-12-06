from __future__ import annotations

import argparse
import os
import requests

WEBHOOK_URL = os.environ.get("DISCORD_WEBHOOK_URL", "").strip()
MAX_BYTES = 8 * 1024 * 1024


def notify_mobile(message: str, mp4_path: str | None = None) -> None:
  if not WEBHOOK_URL or "YOUR_WEBHOOK_URL" in WEBHOOK_URL:
    print("DISCORD_WEBHOOK_URL is not configured; skipping mobile notification.")
    return

  if mp4_path and os.path.isfile(mp4_path):
    size_bytes = os.path.getsize(mp4_path)
    if size_bytes <= MAX_BYTES:
      with open(mp4_path, "rb") as fp:
        resp = requests.post(
            WEBHOOK_URL,
            data={"content": message},
            files={"file": (os.path.basename(mp4_path), fp, "video/mp4")},
            timeout=30,
        )
      resp.raise_for_status()
      return
    message = (
        f"{message}\n"
        f"(Preview MP4 skipped: size {size_bytes} bytes > {MAX_BYTES} bytes: {mp4_path})"
    )

  resp = requests.post(WEBHOOK_URL, json={"content": message}, timeout=15)
  resp.raise_for_status()


if __name__ == "__main__":
  parser = argparse.ArgumentParser()
  parser.add_argument("message", nargs="?", default="Step finished: waiting for human approval in T3 Code.")
  parser.add_argument("--mp4", default=None, help="Optional path to preview MP4 generated in this step.")
  args = parser.parse_args()
  notify_mobile(args.message, args.mp4)
