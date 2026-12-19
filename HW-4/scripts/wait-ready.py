#!/usr/bin/env python3
"""Wait for the two real service databases through Gateway, without external packages."""
import os
import time
import urllib.error
import urllib.request

base = os.environ.get("MARKET_URL", "http://localhost:5100").rstrip("/")
deadline = time.monotonic() + 600
pending = {"orders", "payments"}
while pending and time.monotonic() < deadline:
    for service in list(pending):
        try:
            with urllib.request.urlopen(f"{base}/{service}/health/ready", timeout=3) as response:
                if response.status == 200:
                    pending.remove(service)
        except (urllib.error.URLError, TimeoutError, ConnectionError):
            pass
    if pending:
        time.sleep(1)
if pending:
    raise SystemExit(f"Services did not become ready: {', '.join(sorted(pending))}")
print("Gateway, Orders and Payments are ready.")
