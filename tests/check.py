import json
import random
import subprocess
import sys
import time
from concurrent.futures import ThreadPoolExecutor
from urllib.request import build_opener, ProxyHandler, Request
from urllib.error import HTTPError

user = random.randint(1000000, 1000000000)
base = "http://127.0.0.1:8080"


def api(path, body=None, code=200, uid=user, post=False):
    data = json.dumps(body).encode() if body else None
    method = "POST" if post or body else "GET"
    req = Request(f"{base}/{path}?user_id={uid}", data, {"Content-Type": "application/json"}, method=method)
    try:
        response = build_opener(ProxyHandler({})).open(req, timeout=20)
    except HTTPError as e:
        response = e
    with response:
        raw = response.read()
        assert response.code == code, (path, response.code, raw)
        if code < 400:
            return json.loads(raw)


def order(amount, uid=user):
    result = api("orders", {"amount": amount, "description": "Кружка"}, 202, uid)
    assert result["status"] == "NEW"
    return result["id"]


def wait_for(key, uid=user):
    for _ in range(150):
        row = api("orders/" + key, uid=uid)
        if row["status"] != "NEW":
            return row
        time.sleep(0.2)
    raise TimeoutError(key)


def redis(*args):
    return subprocess.check_output(["docker", "compose", "exec", "-T", "redis", "redis-cli",
                                    "--json", *args], text=True)


api("accounts", post=True, code=201)
api("accounts", post=True, code=409)
api("accounts/top-up", {"amount": -1}, 400)
api("accounts/top-up", {"amount": 1000})
api("orders", {"amount": 0, "description": "Тест"}, 400)
first = order(300)
assert wait_for(first)["status"] == "FINISHED"
api("orders/" + first, uid=user+1, code=404)
assert wait_for(order(701))["reason"] == "INSUFFICIENT_FUNDS"
assert wait_for(order(1, user+1), user+1)["reason"] == "ACCOUNT_NOT_FOUND"
assert api("accounts")["balance"] == 700
print("OK: оплата, два отказа, проверка владельца и валидация")

if "--duplicates" in sys.argv:
    entries = json.loads(redis("XREVRANGE", "payment-requests", "+", "-", "COUNT", "100"))
    fields = next(fields for _, fields in entries if first in str(fields))
    redis("XADD", "payment-requests", "*", *fields)
    fields[fields.index("id")+1] = "repeat-" + first
    redis("XADD", "payment-requests", "*", *fields)
    assert wait_for(order(1))["status"] == "FINISHED"
    assert api("accounts")["balance"] == 699
    api("accounts/top-up", {"amount": 1})
    print("OK: повтор с прежним и новым идентификатором сообщения")

with ThreadPoolExecutor(8) as pool:
    jobs = [pool.submit(order, 25) if i % 2 else pool.submit(api, "accounts/top-up", {"amount": 10})
            for i in range(40)]
    values = [job.result() for job in jobs]
for key in values[1::2]:
    assert wait_for(key)["status"] == "FINISHED"
assert api("accounts")["balance"] == 400
with ThreadPoolExecutor(8) as pool:
    keys = list(pool.map(order, [100] * 10))
states = [wait_for(key)["status"] for key in keys]
assert states.count("FINISHED") == 4 and states.count("CANCELLED") == 6
assert api("accounts")["balance"] == 0
assert len(api("orders")) == (33 if "--duplicates" in sys.argv else 32)
print("OK: параллельные операции и конкуренция за остаток")

if "--restart" in sys.argv:
    api("accounts/top-up", {"amount": 100})
    subprocess.run(["docker", "compose", "stop", "redis"], check=True)
    try:
        key = order(75)
        assert api("orders/" + key)["status"] == "NEW"
    finally:
        subprocess.run(["docker", "compose", "start", "redis"], check=True)
    assert wait_for(key)["status"] == "FINISHED"
    assert api("accounts")["balance"] == 25
    print("OK: восстановление после остановки Redis")
