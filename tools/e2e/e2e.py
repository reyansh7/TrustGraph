#!/usr/bin/env python3
"""End-to-end checks against the running Compose stack. Standard library only.

    deploy/compose/init-secrets.sh
    docker compose -f deploy/compose/compose.yml up -d --build --wait
    python3 tools/e2e/e2e.py              # sign-in, authorisation, idempotency and the native call
    python3 tools/e2e/e2e.py --failures   # also stops services and adds a faulty worker

Prints one line per check and exits 1 if any failed. Nothing is skipped silently.
"""

import argparse
import html.parser
import http.cookiejar
import json
import pathlib
import secrets
import ssl
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid

ROOT = pathlib.Path(__file__).resolve().parents[2]
COMPOSE = ROOT / "deploy/compose/compose.yml"
FAULTS = ROOT / "deploy/compose/compose.faults.yml"
SECRETS = ROOT / "deploy/compose/secrets"
APP = "https://localhost:8443"
PROVIDER = "https://localhost:8444"
TOKEN_URL = PROVIDER + "/realms/trustgraph/protocol/openid-connect/token"

failures = []


def address(url):
    """An address without its query, which carries codes and tokens that must not reach a build log."""
    return url.split("?")[0]


def check(name: str, passed: object, detail: object = ""):
    print(f"{'PASS' if passed else 'FAIL'}  {name}" + ("" if passed else f"  [{detail}]"), flush=True)
    if not passed:
        failures.append(name)
    return passed


def compose(*args, faults=False, quiet=True):
    files = ["-f", str(COMPOSE)] + (["-f", str(FAULTS)] if faults else [])
    done = subprocess.run(["docker", "compose", *files, *args], capture_output=True, text=True, check=False)
    if done.returncode != 0:
        raise RuntimeError(f"docker compose {' '.join(args)} failed:\n{done.stderr}")
    return done.stdout


def logs(service, faults=False):
    return compose("logs", "--no-log-prefix", service, faults=faults)


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


class Client:
    """One browser or machine: its own cookies, and redirects are followed by hand."""

    def __init__(self, tls):
        self.cookies = http.cookiejar.CookieJar()
        self.opener = urllib.request.build_opener(
            urllib.request.HTTPSHandler(context=tls), urllib.request.HTTPCookieProcessor(self.cookies), NoRedirect())

    def send(self, method, url, body=None, headers=None, form=None):
        headers = dict(headers or {})
        data = None
        if form is not None:
            data = urllib.parse.urlencode(form).encode()
        elif body is not None:
            data = body.encode()
            headers.setdefault("Content-Type", "application/json")
        elif method == "POST":
            data = b""
        request = urllib.request.Request(url, data=data, headers=headers, method=method)
        try:
            with self.opener.open(request, timeout=30) as response:
                return response.status, response.headers, response.read().decode()
        except urllib.error.HTTPError as error:
            return error.code, error.headers, error.read().decode()


class LoginForm(html.parser.HTMLParser):
    action = None

    def handle_starttag(self, tag, attrs):
        attributes = dict(attrs)
        if tag == "form" and attributes.get("id") == "kc-form-login":
            self.action = attributes.get("action")


def secret(name):
    return (SECRETS / name).read_text(encoding="ascii")


def machine_token(client):
    status, _, body = client.send("POST", TOKEN_URL, form={
        "grant_type": "client_credentials", "client_id": "trustgraph-cli",
        "client_secret": secret("cli_client_secret")})
    if status != 200:
        raise RuntimeError(f"no machine token: {status} {body[:300]}")
    return json.loads(body)["access_token"]


def machine_token_when_ready(client, seconds=60):
    """A token once the provider answers again: after an outage it takes a moment to reach its database."""
    end = time.monotonic() + seconds
    while True:
        try:
            return machine_token(client)
        except RuntimeError:
            if time.monotonic() > end:
                raise
            time.sleep(2)


def bearer(token, **headers):
    return {"Authorization": f"Bearer {token}", **headers}


def entity(name):
    return json.dumps({"kind": "person", "displayName": name})


def create(client, token, key, name):
    return client.send("POST", APP + "/api/v1/entities", entity(name), bearer(token, **{"Idempotency-Key": key}))


def graph_status(client, token, **headers):
    return client.send("GET", APP + "/api/v1/graph/status", headers=bearer(token, **headers))


def until(seconds, condition):
    end = time.monotonic() + seconds
    while True:
        if condition():
            return True
        if time.monotonic() > end:
            return False
        time.sleep(1)


def machine_checks(tls):
    client = Client(tls)
    for path in ("/health/live", "/health/ready"):
        status, _, _ = client.send("GET", APP + path)
        check(f"{path} answers without a token", status == 200, status)

    status, _, _ = client.send("GET", APP + "/api/v1/graph/status")
    check("without a token the answer is 401", status == 401, status)

    # Signing in needs one realm of the provider; its administration stays inside the network.
    for path in ("/admin/", "/admin/master/console/", "/realms/master/", "/realms/trustgraph/..;/master/",
                 "/resources/..;/admin/", "/resources/..%3b/admin/", "/resources/%2e%2e;/admin/",
                 "/resources/..%5cadmin/", "/resources/%252e%252e/admin/", "/realms/trustgraph/..%3b/master/",
                 "/realms/trustgraph/account", "/realms/trustgraph/clients-registrations/default"):
        status, _, _ = client.send("GET", PROVIDER + path)
        check(f"the provider's {path} is not published", status in (400, 404), status)

    # What a caller claims about the proxy must not reach the provider, which believes the proxy.
    _, _, metadata = client.send("GET", PROVIDER + "/realms/trustgraph/.well-known/openid-configuration",
                                 headers={"X-Forwarded-Prefix": "/claimed", "X-Forwarded-Port": "1"})
    check("a caller cannot change the addresses the provider names",
          "/claimed" not in metadata and "localhost:1/" not in metadata)

    status, _, _ = client.send("POST", PROVIDER + "/realms/trustgraph/protocol/openid-connect/token", form={
        "grant_type": "password", "client_id": "admin-cli", "username": "ingrid", "password": secret("ingrid_password")})
    check("a password cannot be exchanged for a token", status in (400, 401), status)

    proxy = compose("ps", "-q", "caddy").strip()
    settings = subprocess.run(["docker", "inspect", "--format", "{{.Config.User}} {{.HostConfig.ReadonlyRootfs}}", proxy],
                              capture_output=True, text=True, check=True).stdout.split()
    check("the proxy is not root and cannot change its own files", settings == ["1000:1000", "true"], settings)

    token = machine_token(client)
    key = str(uuid.uuid4())
    first, _, created = create(client, token, key, "Ada")
    again, _, repeated = create(client, token, key, "Ada")
    other, _, conflict = create(client, token, key, "Grace")
    check("a machine client creates an entity", first == 201, f"{first} {created}")
    check("the same key and body return the same entity", (again, repeated) == (201, created), f"{again} {repeated}")
    check("the same key with another body is a conflict", other == 409 and "IDEMPOTENCY_KEY_REUSED" in conflict,
          f"{other} {conflict}")

    # The proof that a request reaches native code: its trace ID appears in the worker's log of the engine call.
    trace = secrets.token_hex(16)
    status, _, body = graph_status(client, token, traceparent=f"00-{trace}-{secrets.token_hex(8)}-01")
    answer = json.loads(body) if status == 200 else {}
    check("graph status is answered and ready", answer.get("ready") is True, f"{status} {body}")
    seen = until(10, lambda: any(trace in line and "edges" in line.lower() for line in logs("graph").splitlines()))
    check("the worker logged the engine call under the caller's trace ID", seen, trace)


def sign_in(tls, user):
    browser = Client(tls)
    status, headers, _ = browser.send("GET", APP + "/auth/login?returnUrl=%2F")
    location = headers.get("Location", "")
    check(f"{user}: sign-in goes to the provider", status == 302 and location.startswith(PROVIDER), f"{status} {address(location)}")
    pushed = "request_uri=" in location
    print(f"      (authorisation request {'was pushed to the provider first (PAR)' if pushed else 'is in the address'})")

    status, headers, page = shown(browser, location)
    form = LoginForm()
    form.feed(page)
    if not check(f"{user}: the provider asks for a password", status == 200 and form.action, status):
        return None
    status, headers, page = browser.send("POST", form.action, form={"username": user, "password": secret(f"{user}_password")})
    callback = headers.get("Location", "")
    if not check(f"{user}: the provider sends the browser back", callback.startswith(APP + "/signin-oidc"),
                 f"{status} {address(callback)}"):
        return None
    status, headers, body = browser.send("GET", callback)
    check(f"{user}: the callback starts a session", (status, headers.get("Location")) == (302, "/"), f"{status} {body}")
    # As sent, since a cookie jar forgets how an attribute was written.
    browser.session_cookie = next(
        (line.lower().split("; ") for line in headers.get_all("Set-Cookie") or [] if line.startswith("__Host-session=")), [])
    return browser


def shown(browser, url):
    """What the provider finally shows for an address of its own: it may redirect to itself first, as a browser follows."""
    for _ in range(5):
        status, headers, page = browser.send("GET", url)
        url = headers.get("Location", "")
        if status != 302 or not url.startswith(PROVIDER):
            break
    return status, headers, page


def session_of(browser):
    status, _, body = browser.send("GET", APP + "/api/v1/session")
    return status, json.loads(body) if status == 200 else {}


def browser_post(browser, path, token, origin=APP, body=None, key=None):
    headers = {"Origin": origin}
    if token:
        headers["X-CSRF-Token"] = token
    if key:
        headers["Idempotency-Key"] = key
    return browser.send("POST", APP + path, body, headers)


def browser_checks(tls):
    browser = sign_in(tls, "ingrid")
    if browser is None:
        return
    attributes = browser.session_cookie[1:]
    check("the session cookie is Secure, HttpOnly, SameSite=Lax and for this host alone",
          {"secure", "httponly", "samesite=lax", "path=/"} <= set(attributes)
          and not any(a.startswith("domain=") for a in attributes), attributes)

    status, session = session_of(browser)
    check("the session names its user and roles",
          status == 200 and {"ingest", "analyst"} <= set(session.get("roles", [])), f"{status} {session.get('roles')}")
    token = session.get("antiforgeryToken")

    status, _, body = browser_post(browser, "/api/v1/entities", token, body=entity("Bea"), key="b1-" + str(uuid.uuid4()))
    check("a browser with its token creates an entity", status == 201, f"{status} {body}")
    status, _, _ = browser_post(browser, "/api/v1/entities", None, body=entity("Bea"), key=str(uuid.uuid4()))
    check("without the antiforgery token it is refused", status == 403, status)
    status, _, _ = browser_post(browser, "/api/v1/entities", token, origin="https://evil.example",
                                body=entity("Bea"), key=str(uuid.uuid4()))
    check("from another origin it is refused", status == 403, status)
    status, _, body = browser.send("GET", APP + "/api/v1/graph/status")
    check("the session reads graph status", status == 200, f"{status} {body}")

    compose("restart", "api")
    compose("up", "-d", "--wait", "--no-deps", "api")
    status, _ = session_of(browser)
    check("the session survives a restart of the API", status == 200, status)

    status, _, body = browser_post(browser, "/auth/logout", session_of(browser)[1].get("antiforgeryToken"))
    logout = json.loads(body).get("logoutUrl") if status == 200 else None
    if check("sign-out answers with the provider's sign-out address", status == 200 and logout, status):
        identity = urllib.parse.parse_qs(urllib.parse.urlparse(logout).query).get("id_token_hint", [""])[0]
        status, _, _ = Client(tls).send("GET", APP + "/api/v1/graph/status", headers=bearer(identity))
        check("the ID token in that address is no bearer token for the API", status == 401, status)
        status, headers, page = browser.send("GET", logout)
        check("the provider ends its session and returns to the application",
              (status, headers.get("Location")) == (302, APP + "/"), f"{status} {address(headers.get('Location', ''))}")
        status, headers, _ = browser.send("GET", APP + "/auth/login")
        status, _, page = shown(browser, headers.get("Location", PROVIDER))
        check("signing in again asks for the password", "kc-form-login" in page, status)
    status, _ = session_of(browser)
    check("after sign-out there is no session", status == 401, status)

    reader = sign_in(tls, "rana")
    if reader is None:
        return
    status, session = session_of(reader)
    status, _, _ = browser_post(reader, "/api/v1/entities", session.get("antiforgeryToken"), body=entity("Cy"),
                                key=str(uuid.uuid4()))
    check("a user without the ingest role cannot create", status == 403, status)


def failure_checks(tls):
    client = Client(tls)

    compose("stop", "graph")
    token = machine_token(client)
    status, headers, body = graph_status(client, token)
    check("with no worker, status is 503 and never an empty graph",
          status == 503 and "streams" not in body and headers.get("Retry-After"), f"{status} {body}")
    status, _, body = create(client, token, str(uuid.uuid4()), "Dee")
    check("with no worker, ingestion still works", status == 201, f"{status} {body}")

    try:
        compose("up", "-d", "--no-deps", "graph-faulty", faults=True)
        reached = until(60, lambda: graph_status(client, token)[0] == 503
                        and "injected failure" in logs("graph-faulty", faults=True))
        check("an error from native code is 503 to the caller and logged by the worker", reached)

        # The healthy worker comes back beside the faulty one, and the API is left running: it has to find it.
        compose("start", "graph")
        compose("up", "-d", "--wait", "--no-deps", "graph")
        check("a worker that appears later is found",
              until(90, lambda: all(graph_status(client, token)[0] == 200 for _ in range(4))))
        before = logs("graph-faulty", faults=True).count("injected failure")
        token = machine_token(client)
        answers = [graph_status(client, token)[0] for _ in range(20)]
        after = logs("graph-faulty", faults=True).count("injected failure")
        check("with one worker failing, every request is retried on the other", answers == [200] * 20, answers)
        check("and the failing worker was really asked", after > before, f"{before} -> {after}")
    finally:
        compose("rm", "--stop", "--force", "graph-faulty", faults=True)
        compose("up", "-d", "--wait", "--no-deps", "graph")

    compose("stop", "postgres")
    try:
        status, headers, body = create(client, token, str(uuid.uuid4()), "Eve")
        check("with no database, a write is 503", status == 503 and headers.get("Retry-After"), f"{status} {body}")
        # The readiness answer may be a second old.
        check("and the API is not ready", until(10, lambda: client.send("GET", APP + "/health/ready")[0] == 503))
        live, _, _ = client.send("GET", APP + "/health/live")
        check("but it is alive", live == 200, live)
    finally:
        compose("start", "postgres")
        compose("up", "-d", "--wait", "--no-deps", "postgres")
    token = machine_token_when_ready(client)
    check("after the database returns, everything works again",
          until(60, lambda: create(client, token, str(uuid.uuid4()), "Fay")[0] == 201
                and graph_status(client, token)[0] == 200))


def main():
    arguments = argparse.ArgumentParser(description=__doc__)
    arguments.add_argument("--failures", action="store_true", help="also run the failure checks")
    options = arguments.parse_args()

    with tempfile.TemporaryDirectory() as directory:
        root = pathlib.Path(directory) / "root.crt"
        compose("cp", "caddy:/data/caddy/pki/authorities/local/root.crt", str(root))
        tls = ssl.create_default_context(cafile=str(root))

        machine_checks(tls)
        browser_checks(tls)
        if options.failures:
            failure_checks(tls)

    print(f"{len(failures)} checks failed" + (f": {failures}" if failures else ""))
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
