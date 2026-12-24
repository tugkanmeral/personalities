#!/usr/bin/env python3
"""Validate a batch of PersonaLab personas and save them through the backend API.

Usage:
  python3 import_personas.py <payload.json> --label <country-city-district> --dry-run
  python3 import_personas.py <payload.json> --label <label> [--tenant <id, slug or "platform">] [--update-existing]
  python3 import_personas.py --list --label <label> [--tenant ...]

The payload is a JSON array of persona objects (the editable persona fields, camelCase, no ids).

Sign-in: the account needs the personas:write permission (platform admin or manager). Email and password come from
PERSONALAB_EMAIL and PERSONALAB_PASSWORD or are asked for in the terminal. They are never accepted as arguments, and
neither they nor the session tokens are printed or written anywhere.

Target: a manager always writes to their own tenant. A platform admin must choose with --tenant.

Uses only the Python standard library and never reads appsettings.json.
"""
import argparse
import getpass
import http.client
import http.cookiejar
import json
import os
import re
import subprocess
import sys
import tempfile
import time
import unicodedata
import urllib.error
import urllib.parse
import urllib.request

REPO_ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "..", ".."))
LABEL_RE = re.compile(r"^[a-z0-9]+(-[a-z0-9]+)+$")
MAX_LABEL_LENGTH = 64  # the server cuts longer labels
LOOPBACK_HOSTS = ("localhost", "127.0.0.1", "::1")
BACKEND_PORT = 5022  # the "http" launch profile; the only address this script can start a backend for
PLATFORM = "platform"  # id and slug of the system tenant
EMAIL_VAR, PASSWORD_VAR = "PERSONALAB_EMAIL", "PERSONALAB_PASSWORD"

# Everything else (id, scope, memories, compiled prompt, timestamps) belongs to the server and is not sent.
PERSONA_FIELDS = ("name", "avatarEmoji", "summaryTagline", "demographics", "socioEconomic", "bigFive",
                  "valuesAndInterests")
FACTOR_FIELDS = ("category", "key", "label", "value", "influenceDescription")

HINTS = {
    "persona_limit_reached": "Delete personas of this tenant, or ask the platform admin to raise 'Max custom personas'.",
    "persona_read_only": "This persona comes with a package; only the platform admin can change it.",
    "forbidden": "This account does not have the necessary permission.",
    "tenant_busy": "Run the command again in a moment.",
    "database_unavailable": "Run the command again when the database is reachable.",
    "unauthenticated": "The session has ended (expired, password or role changed, account or tenant disabled). "
                       "Run the command again to sign in.",
}


class ApiFailure(Exception):
    """An error answer of the API. The text holds only the status, the server's message and its code."""

    def __init__(self, status, error, code, retry_after=None):
        self.status, self.code = status, code
        text = f"HTTP {status}: {error or 'no details'}" + (f" [{code}]" if code else "")
        if status == 429:
            text += f" Wait {retry_after or 60} seconds before you try again."
        elif code in HINTS:
            text += " " + HINTS[code]
        super().__init__(text)


class NoAnswer(Exception):
    """The request may or may not have been processed."""


class NoRedirects(urllib.request.HTTPRedirectHandler):
    """A redirect would carry the token to another address."""

    def redirect_request(self, *args, **kwargs):
        return None


class Api:
    """One signed-in session. The access token and the refresh cookie exist only in this object."""

    def __init__(self, base):
        self.base = base
        self._token = None
        self.tenant_id = None
        handlers = [NoRedirects(), urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar())]
        if urllib.parse.urlsplit(base).hostname in LOOPBACK_HOSTS:
            handlers.append(urllib.request.ProxyHandler({}))  # local traffic must not go through a proxy
        self._opener = urllib.request.build_opener(*handlers)

    def call(self, method, path, body=None, timeout=60):
        headers = {"Accept": "application/json"}
        if self._token:
            headers["Authorization"] = "Bearer " + self._token
        if self.tenant_id:
            headers["X-Tenant-Id"] = self.tenant_id
        data = None
        if body is not None:
            data = json.dumps(body).encode()
            headers["Content-Type"] = "application/json"
        request = urllib.request.Request(self.base + path, data=data, method=method, headers=headers)
        try:
            with self._opener.open(request, timeout=timeout) as response:
                raw = response.read()
            return json.loads(raw) if raw else None
        except urllib.error.HTTPError as ex:
            raise read_failure(ex) from None
        except (OSError, http.client.HTTPException, ValueError) as ex:
            raise NoAnswer(f"no usable answer from {self.base} ({type(ex).__name__})") from ex

    def sign_in(self, email, password):
        session = self.call("POST", "/api/auth/login", {"email": email, "password": password})
        self._token = session["accessToken"]
        return session["user"]

    def sign_out(self):
        """Without this, every run would leave a session open until its refresh token expires."""
        self._token = None
        try:
            self.call("POST", "/api/auth/logout", timeout=15)
        except (ApiFailure, NoAnswer):
            print("Warning: could not sign out; the session stays open until it expires.", file=sys.stderr)


def read_failure(ex):
    try:
        body = json.loads(ex.read())
        error, code = body.get("error"), body.get("code")
    except Exception:
        error = code = None
    return ApiFailure(ex.code, printable(error), printable(code), printable(ex.headers.get("Retry-After")))


def printable(text):
    return "".join(c for c in text if c.isprintable())[:300] if isinstance(text, str) else None


# ================= BACKEND =================

def check_base_url(value):
    base = value.rstrip("/")
    try:
        parts = urllib.parse.urlsplit(base)
        host, _ = parts.hostname, parts.port
    except ValueError:
        sys.exit("--base-url is not a valid address.")
    if parts.scheme not in ("http", "https") or not host or parts.username or parts.query or parts.fragment:
        sys.exit("--base-url must look like http://localhost:5022 or https://personas.example.com.")
    if parts.scheme == "http" and host not in LOOPBACK_HOSTS:
        sys.exit(f"Refusing to send a password to {host} over plain http. Use https.")
    return base


def backend_is_up(api):
    """True = ready, False = nothing listens there. Stops when something else answers."""
    try:
        if api.call("GET", "/api/health", timeout=5) == {"status": "ok"}:
            return True
        found = "an unexpected answer"
    except ApiFailure as ex:
        found = f"HTTP {ex.status}"
    except NoAnswer as ex:
        cause = getattr(ex.__cause__, "reason", ex.__cause__)
        if isinstance(cause, ConnectionRefusedError):
            return False
        found = str(ex)
    sys.exit(f"{api.base} does not answer like a current PersonaLab backend ({found}). Another program or an outdated "
             "build may be running there. Nothing was started or saved.")


def ensure_backend(api, no_start):
    if backend_is_up(api):
        return
    parts = urllib.parse.urlsplit(api.base)
    startable = parts.scheme == "http" and parts.hostname in LOOPBACK_HOSTS and parts.port == BACKEND_PORT
    if no_start or not startable:
        sys.exit(f"No backend is running at {api.base}. Start it first (cd backend && dotnet run).")

    log_path = os.path.join(tempfile.gettempdir(), "personalab-backend.log")
    print("No backend is running. Starting it with the settings and the database of backend/appsettings.json "
          f"(log: {log_path}) ...")
    env = {name: value for name, value in os.environ.items() if name not in (EMAIL_VAR, PASSWORD_VAR)}
    log = os.open(log_path, os.O_WRONLY | os.O_CREAT | os.O_APPEND, 0o600)
    try:
        process = subprocess.Popen(
            ["dotnet", "run", "--project", os.path.join(REPO_ROOT, "backend"), "--launch-profile", "http"],
            stdin=subprocess.DEVNULL, stdout=log, stderr=subprocess.STDOUT, env=env, start_new_session=True)
    except OSError as ex:
        sys.exit(f"Could not run 'dotnet' ({type(ex).__name__}). Is the .NET 10 SDK installed?")
    finally:
        os.close(log)

    for _ in range(90):
        if process.poll() is not None:
            sys.exit(f"The backend stopped during start-up; see {log_path}. A common cause is a missing "
                     "JwtSettings:SigningKey (README, Configuration).")
        if backend_is_up(api):
            print(f"The backend is up and is left running. Stop it with: kill -- -{process.pid}")
            return
        time.sleep(1)
    sys.exit(f"The backend was not ready after 90 seconds; see {log_path}. Stop it with: kill -- -{process.pid}")


# ================= SIGN-IN AND TARGET =================

def check_credentials_source():
    missing = [name for name in (EMAIL_VAR, PASSWORD_VAR) if not os.environ.get(name)]
    if missing and not sys.stdin.isatty():
        sys.exit(f"Not signed in: {' and '.join(missing)} not set, and there is no terminal to ask in.\n"
                 "Run this command in your own terminal, or set both variables in the environment first.")


def read_credentials(base):
    email, password = os.environ.get(EMAIL_VAR), os.environ.get(PASSWORD_VAR)
    if not email or not password:
        print(f"Sign in to {base}")
    return (email or input("Email: ")).strip(), password or getpass.getpass("Password (hidden): ")


def sign_in(api):
    email, password = read_credentials(api.base)
    try:
        return api.sign_in(email, password)
    except ApiFailure as ex:
        if ex.status == 401:
            sys.exit("Sign-in failed: wrong email or password, or the account or its tenant is disabled.")
        raise


def choose_target(api, user, requested):
    """Sets the tenant of all later calls and returns (description, scope of new personas)."""
    if "tenants:impersonate" not in user["permissions"]:
        if requested and requested != user["tenantId"]:
            sys.exit(f"This account can only work in its own tenant, {user['tenantName']}. Leave out --tenant.")
        return f"tenant {user['tenantName']}", "tenant"

    if not requested:
        sys.exit("Choose where the personas belong:\n"
                 f"  --tenant {PLATFORM}    global personas, offered to tenants through packages\n"
                 "  --tenant <id or slug>  personas of one customer tenant")
    if requested == PLATFORM:
        return "global personas (platform)", "global"

    tenants = api.call("GET", "/api/tenants")
    match = next((t for t in tenants if requested in (t["id"], t["slug"])), None)
    if match is None:
        sys.exit(f"There is no tenant with the id or slug '{requested}'. Known slugs: "
                 + ", ".join(sorted(t["slug"] for t in tenants)))
    api.tenant_id = match["id"]
    return f"tenant {match['name']} ({match['slug']})", "tenant"


# ================= PERSONAS =================

def name_key(name):
    return unicodedata.normalize("NFC", name.strip()).casefold()


def validate(personas, catalog, label):
    errors = []
    dropdowns = {
        ("demographics", "gender"): "genders",
        ("demographics", "growingUpEnvironment"): "growingUpEnvironments",
        ("demographics", "maritalStatus"): "maritalStatuses",
        ("socioEconomic", "childhoodFinancialStatus"): "childhoodFinancialStatuses",
        ("socioEconomic", "currentFinancialStatus"): "currentFinancialStatuses",
        ("socioEconomic", "educationLevel"): "educationLevels",
        ("socioEconomic", "educationField"): "educationFields",
        ("socioEconomic", "financialAttitude"): "financialAttitudes",
        ("valuesAndInterests", "coreMotivation"): "coreMotivations",
        ("valuesAndInterests", "decisionStyle"): "decisionStyles",
    }
    errors += validate_label(label)
    seen = set()
    for i, p in enumerate(personas, 1):
        if not isinstance(p, dict):
            errors.append(f"#{i}: must be a JSON object")
            continue
        name = p.get("name") if isinstance(p.get("name"), str) else ""
        who = f"#{i} {name or '<no name>'}"
        if not name.strip():
            errors.append(f"{who}: name is required")
        elif name_key(name) in seen:
            errors.append(f"{who}: duplicate name in batch")
        seen.add(name_key(name))
        for (section, field), cat_key in dropdowns.items():
            val = (p.get(section) or {}).get(field)
            if val not in catalog.get(cat_key, []):
                errors.append(f"{who}: {section}.{field} = {val!r} is not in catalog '{cat_key}'")
        age = (p.get("demographics") or {}).get("age")
        if not isinstance(age, int) or not 0 <= age <= 110:
            errors.append(f"{who}: demographics.age must be an integer 0-110")
        for trait in ("openness", "conscientiousness", "extraversion", "agreeableness", "neuroticism"):
            v = (p.get("bigFive") or {}).get(trait)
            if not isinstance(v, int) or not 0 <= v <= 100:
                errors.append(f"{who}: bigFive.{trait} must be an integer 0-100")
        if not (p.get("demographics") or {}).get("city") or not (p.get("demographics") or {}).get("country"):
            errors.append(f"{who}: demographics.city and demographics.country are required")
        if not str((p.get("socioEconomic") or {}).get("profession") or "").strip():
            errors.append(f"{who}: socioEconomic.profession is required")
        if not (p.get("valuesAndInterests") or {}).get("interests"):
            errors.append(f"{who}: valuesAndInterests.interests must not be empty")
        for cf in p.get("customFactors") or []:
            for f in FACTOR_FIELDS:
                if not isinstance(cf, dict) or not str(cf.get(f, "")).strip():
                    errors.append(f"{who}: customFactor missing '{f}'")
    return errors


def validate_label(label):
    if not LABEL_RE.match(label):
        return [f"label '{label}' must be kebab-case like 'turkey-istanbul-cekmekoy'"]
    if len(label) > MAX_LABEL_LENGTH:
        return [f"label '{label}' must have at most {MAX_LABEL_LENGTH} characters"]
    return []


def load_batch(path, label):
    try:
        with open(path, encoding="utf-8") as file:
            personas = json.load(file)
    except (OSError, ValueError) as ex:
        sys.exit(f"Cannot read {path} as JSON: {ex}")
    if not isinstance(personas, list) or not personas:
        sys.exit("Payload must be a non-empty JSON array of personas.")
    with open(os.path.join(REPO_ROOT, "backend", "Seeds", "factor-catalog.json"), encoding="utf-8") as file:
        catalog = json.load(file)
    errors = validate(personas, catalog, label)
    if errors:
        sys.exit("VALIDATION FAILED:\n" + "\n".join(f"  - {e}" for e in errors))
    print(f"Validation OK: {len(personas)} personas, label '{label}'.")
    return personas


def to_request(persona, label, existing):
    """The body for POST /api/personas. Only an update carries an id, and it is the one the server gave us."""
    body = {field: persona[field] for field in PERSONA_FIELDS if field in persona}
    body["name"] = persona["name"].strip()
    body["customFactors"] = [{f: cf[f] for f in FACTOR_FIELDS} for cf in persona.get("customFactors") or []]
    # Saving replaces the labels, and a lost label could take a global persona out of a package
    body["labels"] = sorted({label, *(persona.get("labels") or []), *(existing["labels"] if existing else [])})
    if existing:
        body["id"] = existing["id"]
    return body


def get_group(api, label):
    return api.call("GET", "/api/personas?" + urllib.parse.urlencode({"label": label}))


def plan_batch(group, personas, label, update_existing):
    """Matches the batch with the saved group by name. Returns [(name, request body)] or stops before any write."""
    by_name = {}
    for saved in group:
        by_name.setdefault(name_key(saved["name"]), []).append(saved)

    clashes = [p["name"] for p in personas if name_key(p["name"]) in by_name]
    if clashes and not update_existing:
        sys.exit(f"These names already exist in the group '{label}'. Nothing was saved. Choose other names, or use "
                 "--update-existing to replace their definitions:\n  " + "\n  ".join(clashes))

    plan = []
    for persona in personas:
        matches = by_name.get(name_key(persona["name"]), [])
        editable = [m for m in matches if not m["isReadOnly"]]
        if len(editable) > 1:
            sys.exit(f"The name '{persona['name']}' belongs to {len(editable)} personas in this group. Nothing was "
                     "saved. Rename or delete the duplicates in the Persona Studio first.")
        if matches and not editable:
            print(f"skipped  {persona['name']}: comes with a package and is read-only here")
            continue
        plan.append((persona["name"].strip(), to_request(persona, label, editable[0] if editable else None)))
    return plan


def save_batch(api, plan, label, new_scope):
    done = []
    for name, body in plan:
        problem = None
        try:
            saved = api.call("POST", "/api/personas", body)
            print(f"{'updated' if 'id' in body else 'created'}  {saved['id']}  {saved['name']}")
            if label not in saved["labels"] or ("id" not in body and saved["scope"] != new_scope):
                problem = "it was saved, but not with the expected label or owner. Check it in the Persona Studio."
        except ApiFailure as ex:
            problem = str(ex)
        except NoAnswer as ex:
            problem = f"{ex}. It may or may not have been saved."
        if problem:
            rest = [n for n, _ in plan[len(done) + 1:]]
            sys.exit(f"Stopped at '{name}': {problem}\n"
                     f"Saved before that: {', '.join(done) or 'none'}\n"
                     f"Not sent: {', '.join(rest) or 'none'}\n"
                     "After fixing the cause, run the same command with --update-existing to finish the batch.")
        done.append(name)
    print(f"Done: {len(done)} personas saved with label '{label}'.")


# ================= MAIN =================

def run_session(api, args, personas):
    user = sign_in(api)
    try:
        needed = "personas:read" if args.list else "personas:write"
        if needed not in user["permissions"]:
            sys.exit(f"This account does not have the permission {needed}. Use a manager or platform admin account.")
        target, new_scope = choose_target(api, user, args.tenant)
        print(f"Target: {target}")

        group = get_group(api, args.label)
        if args.list:
            for p in group:
                note = "  (from a package, read-only)" if p["isReadOnly"] else ""
                print(f"{p['id']}  {p['name']}, {p['demographics']['age']}, {p['socioEconomic']['profession']}{note}")
            print(f"{len(group)} personas with label '{args.label}'.")
            return

        if new_scope == "global":
            print(f"Tenants see them only after a package with the key '{args.label}' is published, allowed for the "
                  "tenant and switched on by its manager. This script does not create packages.")
        save_batch(api, plan_batch(group, personas, args.label, args.update_existing), args.label, new_scope)
    finally:
        api.sign_out()


def parse_args(argv):
    ap = argparse.ArgumentParser(
        description="Validate PersonaLab personas and save them through the backend API.",
        epilog=f"Credentials come from {EMAIL_VAR} and {PASSWORD_VAR} or are asked for in the terminal.")
    ap.add_argument("payload", nargs="?", help="JSON array of personas")
    ap.add_argument("--label", required=True, help="group label, e.g. turkey-istanbul-cekmekoy")
    ap.add_argument("--dry-run", action="store_true", help="validate only: no network, no sign-in")
    ap.add_argument("--list", action="store_true", help="show the saved personas with this label")
    ap.add_argument("--tenant", help=f"platform admin only: tenant id or slug, or '{PLATFORM}' for global personas")
    ap.add_argument("--update-existing", action="store_true",
                    help="replace the definition of personas with the same name in this group")
    ap.add_argument("--base-url", default=f"http://localhost:{BACKEND_PORT}")
    ap.add_argument("--no-start", action="store_true", help="never start the backend")
    args = ap.parse_args(argv)
    if args.list and args.payload or not args.list and not args.payload:
        ap.error("give either a payload file or --list")
    return args


def main(argv=None):
    args = parse_args(argv)
    if args.list:
        if errors := validate_label(args.label):
            sys.exit(errors[0])
        personas = None
    else:
        personas = load_batch(args.payload, args.label)
    if args.dry_run:
        return

    api = Api(check_base_url(args.base_url))
    check_credentials_source()
    try:
        ensure_backend(api, args.no_start)
        run_session(api, args, personas)
    except (ApiFailure, NoAnswer) as ex:
        sys.exit(f"Stopped: {ex}")
    except (KeyboardInterrupt, EOFError):
        sys.exit("\nCancelled.")


if __name__ == "__main__":
    main()
