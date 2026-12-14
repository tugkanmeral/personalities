---
name: district-persona-generator
description: >-
  Use this skill when the user gives a location (e.g. "Istanbul/Çekmeköy") and wants a set of
  realistic PersonaLab personas generated from that district's real demographic and sociological
  structure. It researches the district, designs a varied cohort, assigns catalog-calibrated
  values, asks for confirmation, then saves the personas through POST /api/personas
  (starting the backend if needed) with a shared group label like turkey-istanbul-cekmekoy.
---

# District Persona Generator Skill

Turns a place name into a **coherent, varied set of personas** that look like the people who really live there, and saves them straight into PersonaLab's database through the backend API. No seed/pack JSON file is committed to the repo.

Inputs from the user:
- **Location** (required): `Country/City/District`, e.g. `Istanbul/Çekmeköy`. If the country is not obvious, ask.
- **Count** (optional, default **6**): e.g. "8 people". The user may also narrow the scope ("only young people", "5 students at Özyeğin").

---

## Non-negotiable guardrails (from `AGENTS.md`)

1. **No answer-spoiling hints.** Never write "if asked about X, answer Y" or "complains about traffic". Describe only *life conditions and psychological/developmental factors*; the LLM infers behavior.
2. **No hardcoded persona data in C#.** Everything goes through the API as data.
3. **English only** for all profile fields, `customFactors`, tags and descriptions. Names, `city`, and place names keep their authentic spelling (`"Mehmet Yılmaz"`, `"Çekmeköy, Istanbul"`, `"Turkey"`).
4. **Never read or print `backend/appsettings.json` / `.env*`** and never put secrets in any file or chat message.
5. Never overwrite `backend/appsettings.json`.

---

## Workflow

### Step 1 — Research the district (web search)
Search for real, recent data and keep short source notes for the summary table:
- population and age distribution, household size
- education level, universities/campuses in the district
- income and housing structure (gated complexes vs. dense apartments vs. older neighborhoods)
- main neighborhoods/sub-areas and how they differ socially and economically
- main employment sectors, commute patterns, public transit
- migration profile (locals, internal migrants, newcomers), religious/cultural texture only where it is factual and relevant

Use approximate statements when numbers are uncertain; **never invent precise statistics**.

### Step 2 — Design the cohort matrix (do not stereotype)
Plan the whole set before writing any persona. Cover different axes at once:
- **Age/life stage:** student, early-career, parent in their 30s, mid-career/shop owner, retiree, etc. (children only if the district data and the user's scope justify it).
- **Sub-area / housing type** (maps to `Neighborhood & Housing` below).
- **Socio-economic trajectory:** vary `childhoodFinancialStatus` → `currentFinancialStatus`; include upward and downward mobility, not only stable paths.
- **Big-Five spread:** realistic distribution. Do not leave everyone at 50 or at extremes; make combinations plausible but not formulaic.
- **Gender, marital status, profession** proportionate to the district.

**Scaling rule for larger counts.** As the count grows, create *variations inside the district's real strata* instead of cloning one archetype. Weight the mix by what the data says about that stratum. Example: "5 students at Özyeğin University (Çekmeköy)" → the university is private and tuition is high, so most should come from upper-middle/wealthy families with `Dependent on Family (Child / Student)`, but vary department, hometown (local vs. moved from another city), personality, and include at most one or two on a scholarship (modest childhood income, higher conscientiousness/financial pressure). Each persona still needs a distinct name, profession/major, background, interests and Big-Five profile.

### Step 3 — Assign values calibrated to the catalog
- **Read `backend/Seeds/factor-catalog.json` at run time** and choose dropdown fields **verbatim** from it: `gender`, `growingUpEnvironment`, `maritalStatus`, `childhoodFinancialStatus`, `currentFinancialStatus`, `educationLevel`, `educationField`, `financialAttitude`, `coreMotivation`, `decisionStyle`. Do not hardcode option lists in this skill; the catalog is the source of truth.
- Free-text fields: `profession`, `interests` (may reuse `suggestedInterests` or add specific ones), `dislikes`, `speechStyleNote` (optional, about *how* they speak, never *what* they answer).
- `avatarEmoji`: pick a fitting emoji. `summaryTagline` may be left empty (the compiler generates it).
- Put district-specific realities in `customFactors`, preferably using the catalog templates `neighborhood_housing_type`, `daily_commute_pattern`, `local_roots_migration` (category/key/label copied from the template; `value` is specific, e.g. the actual sub-area; `influenceDescription` explains how it shapes the character's outlook, in neutral third-person terms). Other templates (`media_consumption_habit`, `tech_adoption_level`, ...) can be added where they fit.

Persona JSON shape (camelCase, same as `PersonaCharacter`):

```json
{
  "name": "…", "avatarEmoji": "…", "summaryTagline": "",
  "demographics": {"age": 0, "gender": "…", "country": "Turkey", "city": "Çekmeköy, Istanbul", "growingUpEnvironment": "…", "maritalStatus": "…"},
  "socioEconomic": {"childhoodFinancialStatus": "…", "currentFinancialStatus": "…", "educationLevel": "…", "educationField": "…", "profession": "…", "financialAttitude": "…"},
  "bigFive": {"openness": 0, "conscientiousness": 0, "extraversion": 0, "agreeableness": 0, "neuroticism": 0},
  "valuesAndInterests": {"interests": ["…"], "dislikes": [], "coreMotivation": "…", "decisionStyle": "…", "speechStyleNote": ""},
  "customFactors": [{"category": "…", "key": "…", "label": "…", "value": "…", "influenceDescription": "…"}]
}
```

### Step 4 — Show a summary and get approval BEFORE saving
Present a compact table: Name, Age, Sub-area/profile, childhood → current financial status, Big-Five (O/C/E/A/N), main interests, profession. Add 1-2 lines on the data points that drove the mix. Let the user tweak ("raise #3's age", "add a young entrepreneur") and regenerate. **Do not write to the database until the user approves.**

### Step 5 — Validate and save through the API
1. Write the approved array (no ids, no labels needed) to a temporary file **outside the repo** (use the session scratchpad or the OS temp dir).
2. Dry-run validation (no backend, no writes):
   ```bash
   python3 .agents/skills/district-persona-generator/scripts/import_personas.py <payload.json> --label turkey-istanbul-cekmekoy --dry-run
   ```
   Fix every reported error (catalog mismatch, Big-Five range, missing fields) and re-run.
3. Import for real:
   ```bash
   python3 .agents/skills/district-persona-generator/scripts/import_personas.py <payload.json> --label turkey-istanbul-cekmekoy
   ```
   The script: starts the backend (`dotnet run --project backend --launch-profile http`, port 5022) if it is not reachable, waits until ready, assigns deterministic ids (`<label>-<name-slug>`) and adds the group label to every persona, **refuses to overwrite existing ids** unless `--allow-overwrite` is passed, then `POST /api/personas` each persona (the backend compiles `SynthesizedProfile` and `CompiledSystemPromptMd`). Re-running with `--allow-overwrite` updates the same personas instead of duplicating them.
4. Report the saved names and ids, the label, and whether the script started the backend (it is left running; mention its pid).

### Label convention
`<country>-<city>-<district>`: lowercase ASCII kebab-case with Turkish characters transliterated (`ç→c, ğ→g, ı→i, ö→o, ş→s, ü→u`), e.g. `turkey-istanbul-cekmekoy`. Add extra labels only if the user asks. The UI shows labels as `#label` chips and lets the user filter the Persona Pool by group. Labels are organizational metadata and are never part of the compiled system prompt.

### Adding more people to an existing district
Use the same label. Pick names that do not collide with existing ids; check `GET /api/personas` (filter by label) first and make the new people complement, not duplicate, the existing mix.

---

## Quality checklist before presenting
- [ ] Every dropdown value exists verbatim in `factor-catalog.json`
- [ ] Mix reflects district research, with real internal variation; nobody is a caricature
- [ ] Big-Five values are varied and plausible; childhood→current trajectories are varied
- [ ] No sentence tells the persona how to answer any question
- [ ] All text is English except names/place names
- [ ] No secrets in any file or message
