#!/usr/bin/env python3
"""Exercise the running demo on a fresh, disposable database."""
from concurrent.futures import ThreadPoolExecutor
import json
import sys
from urllib.error import HTTPError
from urllib.request import urlopen, Request

BASE = sys.argv[1].rstrip("/") if len(sys.argv) > 1 else "http://127.0.0.1:5073"

def call(path, payload=None, origin=None):
    headers = {"Content-Type": "application/json"}
    if origin:
        headers["Origin"] = origin
    data = json.dumps(payload).encode() if payload is not None else None
    request = Request(BASE + path, headers=headers, data=data)
    try:
        with urlopen(request, timeout=15) as response:
            return response.status, json.load(response)
    except HTTPError as error:
        # Empty responses are valid for malformed or oversized transport data.
        return error.code, None

assert call("/api/health") == (200, {"status": "ok"})
code, queue = call("/api/cases")
assert code == 200 and len(queue["cases"]) == 4
fixture = next(c for c in queue["cases"] if c["reference"] == "CC-1042")
detail_path = f"/api/cases/{fixture['id']}"
write_path = detail_path + "/transitions"
code, before = call(detail_path)
assert code == 200 and before["clockState"] == "paused" and len(before["history"]) == 3
assert before["remainingMinutes"] == 370
write = {"status": "investigating", "note": "Fixture response verified.", "expectedVersion": before["version"]}
assert call(write_path, {**write, "note": "  "})[0] == 400
assert call(write_path, {**write, "status": "resolved"})[0] == 422
assert call(write_path, write, origin="https://example.invalid")[0] == 403
assert call(write_path, {**write, "note": "x" * 9000})[0] == 413
with ThreadPoolExecutor(max_workers=2) as workers:
    concurrent = sorted(workers.map(lambda _: call(write_path, write, origin=BASE)[0], range(2)))
assert concurrent == [200, 409], concurrent
code, after = call(detail_path)
assert code == 200 and after["version"] == before["version"] + 1
assert len(after["history"]) == len(before["history"]) + 1
assert after["history"][-1]["note"] == write["note"]
assert after["status"] == "investigating"
print("PASS HTTP smoke: SLA snapshot, validation, request guards, one concurrent winner, no duplicate audit.")
