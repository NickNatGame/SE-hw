#!/usr/bin/env python3
"""Explicit failure tests against this Compose stack. Always restore stopped containers."""
import json
import subprocess
import time
import urllib.error
import urllib.request
import uuid
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
BASE = "http://localhost:5100"
USER = str(uuid.uuid4())
stopped = set()


def compose(action, service):
    print(f"Compose: {action} {service}", flush=True)
    command = ["docker", "compose", "stop", service] if action == "stop" else [
        "docker", "compose", "up", "-d", "--no-deps", "--wait", "--wait-timeout", "180", service]
    subprocess.run(command, cwd=ROOT, check=True)
    if action == "stop":
        stopped.add(service)
    else:
        stopped.discard(service)


def request(method, path, body=None):
    headers = {"X-User-Id": USER, "Idempotency-Key": str(uuid.uuid4())}
    if body is not None:
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(BASE + path, method=method, headers=headers,
                                 data=None if body is None else json.dumps(body).encode())
    with urllib.request.urlopen(req, timeout=10) as response:
        return json.load(response)


def order():
    return request("POST", "/api/orders", {"amount": 10, "description": "Проверка восстановления"})["id"]


def wait_paid(order_id):
    deadline = time.monotonic() + 120
    while time.monotonic() < deadline:
        try:
            if request("GET", f"/api/orders/{order_id}")["status"] == "FINISHED":
                return
        except (urllib.error.URLError, TimeoutError):
            pass
        time.sleep(0.5)
    raise AssertionError(f"Order {order_id} did not finish after recovery")


try:
    request("POST", "/api/accounts")
    request("POST", "/api/accounts/topups", {"amount": 100})
    compose("stop", "rabbitmq")
    first = order()
    assert request("GET", f"/api/orders/{first}")["status"] == "NEW"
    assert request("GET", "/api/accounts/balance")["balance"] == 100
    compose("start", "rabbitmq")
    wait_paid(first)
    assert request("GET", "/api/accounts/balance")["balance"] == 90
    print("PASS: broker outage preserves Order + Outbox; delivery resumes.")

    compose("stop", "payments")
    second = order()
    assert request("GET", f"/api/orders/{second}")["status"] == "NEW"
    compose("start", "payments")
    wait_paid(second)
    assert request("GET", "/api/accounts/balance")["balance"] == 80
    print("PASS: payment consumer outage preserves queued requests.")

    compose("stop", "rabbitmq")
    third = order()
    compose("stop", "orders")
    compose("start", "orders")
    compose("start", "rabbitmq")
    wait_paid(third)
    assert request("GET", "/api/accounts/balance")["balance"] == 70
    print("PASS: Orders restart preserves the unpublished Outbox.")
finally:
    for service in sorted(stopped):
        subprocess.run(["docker", "compose", "up", "-d", "--no-deps", service], cwd=ROOT, check=False)
