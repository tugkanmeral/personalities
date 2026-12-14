#!/usr/bin/env python3
"""Validate a batch of PersonaLab personas and upsert them through the backend API.

Usage:
  python3 import_personas.py <payload.json> --label <country-city-district> [--dry-run] [--allow-overwrite]
                             [--base-url http://localhost:5022] [--no-start]

The payload is a JSON array of persona objects (PersonaCharacter shape, camelCase).
Steps: validate against /api/factors/catalog -> ensure backend is running (start it if not)
-> assign deterministic ids + group label -> refuse id collisions unless --allow-overwrite
-> POST /api/personas for each persona.

Uses only the Python standard library. Never prints secrets and never reads appsettings.json.
"""
import argparse, json, os, re, subprocess, sys, time, unicodedata, urllib.request, urllib.error

REPO_ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "..", ".."))
LABEL_RE = re.compile(r"^[a-z0-9]+(-[a-z0-9]+)+$")


def slugify(text):
    text = text.replace("ı", "i").replace("İ", "i")
    text = unicodedata.normalize("NFKD", text).encode("ascii", "ignore").decode()
    return re.sub(r"[^a-z0-9]+", "-", text.lower()).strip("-")


def http(method, url, body=None, timeout=60):
    data = json.dumps(body).encode() if body is not None else None
    req = urllib.request.Request(url, data=data, method=method, headers={"Content-Type": "application/json"})
    with urllib.request.urlopen(req, timeout=timeout) as resp:
        raw = resp.read()
        return json.loads(raw) if raw else None


def backend_up(base):
    try:
        urllib.request.urlopen(base + "/api/factors/catalog", timeout=3).read()
        return True
    except Exception:
        return False


def ensure_backend(base, no_start):
    if backend_up(base):
        return None
    if no_start:
        sys.exit(f"Backend is not reachable at {base} and --no-start was given.")
    log_path = os.path.join(os.environ.get("TMPDIR", "/tmp"), "personalab-backend.log")
    print(f"Backend is down; starting it (log: {log_path}) ...")
    log = open(log_path, "ab")
    proc = subprocess.Popen(
        ["dotnet", "run", "--project", os.path.join(REPO_ROOT, "backend"), "--launch-profile", "http"],
        stdout=log, stderr=subprocess.STDOUT, start_new_session=True)
    for _ in range(90):
        if backend_up(base):
            print(f"Backend is up (pid {proc.pid}); it was started by this script and is left running.")
            return proc.pid
        if proc.poll() is not None:
            sys.exit(f"Backend exited early; see {log_path}")
        time.sleep(1)
    sys.exit(f"Backend did not become ready in 90s; see {log_path}")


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
    if not LABEL_RE.match(label):
        errors.append(f"label '{label}' must be kebab-case like 'turkey-istanbul-cekmekoy'")
    seen = set()
    for i, p in enumerate(personas, 1):
        who = f"#{i} {p.get('name', '<no name>')}"
        if not p.get("name", "").strip():
            errors.append(f"{who}: name is required")
        if p.get("name") in seen:
            errors.append(f"{who}: duplicate name in batch")
        seen.add(p.get("name"))
        for (section, field), cat_key in dropdowns.items():
            val = (p.get(section) or {}).get(field)
            if val not in catalog.get(cat_key, []):
                errors.append(f"{who}: {section}.{field} = {val!r} is not in catalog '{cat_key}'")
        for f in ("age",):
            if not isinstance((p.get("demographics") or {}).get(f), int) or not 0 <= p["demographics"][f] <= 110:
                errors.append(f"{who}: demographics.age must be an integer 0-110")
        for trait in ("openness", "conscientiousness", "extraversion", "agreeableness", "neuroticism"):
            v = (p.get("bigFive") or {}).get(trait)
            if not isinstance(v, int) or not 0 <= v <= 100:
                errors.append(f"{who}: bigFive.{trait} must be an integer 0-100")
        if not (p.get("demographics") or {}).get("city") or not (p.get("demographics") or {}).get("country"):
            errors.append(f"{who}: demographics.city and demographics.country are required")
        if not (p.get("socioEconomic") or {}).get("profession", "").strip():
            errors.append(f"{who}: socioEconomic.profession is required")
        if not (p.get("valuesAndInterests") or {}).get("interests"):
            errors.append(f"{who}: valuesAndInterests.interests must not be empty")
        for cf in p.get("customFactors", []):
            for f in ("category", "key", "label", "value", "influenceDescription"):
                if not str(cf.get(f, "")).strip():
                    errors.append(f"{who}: customFactor missing '{f}'")
    return errors


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("payload")
    ap.add_argument("--label", required=True)
    ap.add_argument("--base-url", default="http://localhost:5022")
    ap.add_argument("--dry-run", action="store_true", help="validate only; no backend start, no writes")
    ap.add_argument("--allow-overwrite", action="store_true")
    ap.add_argument("--no-start", action="store_true")
    a = ap.parse_args()

    personas = json.load(open(a.payload, encoding="utf-8"))
    if not isinstance(personas, list) or not personas:
        sys.exit("Payload must be a non-empty JSON array of personas.")

    catalog_path = os.path.join(REPO_ROOT, "backend", "Seeds", "factor-catalog.json")
    catalog = json.load(open(catalog_path, encoding="utf-8"))
    errors = validate(personas, catalog, a.label)
    if errors:
        print("VALIDATION FAILED:")
        for e in errors:
            print("  -", e)
        sys.exit(1)
    print(f"Validation OK: {len(personas)} personas, label '{a.label}'.")
    if a.dry_run:
        return

    ensure_backend(a.base_url, a.no_start)
    existing = {p["id"] for p in http("GET", a.base_url + "/api/personas")}

    for p in personas:
        p["id"] = p.get("id") or f"{a.label}-{slugify(p['name'])}"
        labels = set(p.get("labels") or [])
        labels.add(a.label)
        p["labels"] = sorted(labels)
        p.setdefault("customFactors", [])
        for cf in p["customFactors"]:
            cf.setdefault("id", slugify(cf["key"])[:8] or "cf")
    clashes = [p["id"] for p in personas if p["id"] in existing]
    if clashes and not a.allow_overwrite:
        sys.exit("These ids already exist (re-run with --allow-overwrite to replace them):\n  " + "\n  ".join(clashes))

    for i, p in enumerate(personas):
        saved = http("POST", a.base_url + "/api/personas", p)
        if i == 0 and a.label not in (saved.get("labels") or []):
            sys.exit(
                "The running backend dropped the 'labels' field: it is an outdated build started before label "
                "support was added. The first persona was saved WITHOUT its label; nothing else was sent.\n"
                "Restart the backend (stop the old process, then re-run this script so it starts a fresh build) "
                "and re-run with --allow-overwrite.")
        print(f"saved {saved['id']}  {saved['name']}  — {saved.get('summaryTagline', '')}")
    print(f"Done: {len(personas)} personas upserted with label '{a.label}'.")


if __name__ == "__main__":
    main()
