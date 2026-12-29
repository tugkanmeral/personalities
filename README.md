# PersonaLab — Synthetic Persona Builder & Multi-Agent Decision Arena

A hybrid (`JSON DNA + Compiled Markdown System Prompt`) platform for creating synthetic AI personas with distinct demographic, socio-economic, and psychological (**Big-Five**) backgrounds, and querying multiple personas simultaneously to compare their natural responses, option rankings, and inner monologues.

The platform is **multi-tenant**: every customer has a separate workspace with its own team, personas, chats, and memories. Everyone signs in, and what they can do depends on their role. Customers use the **tenant app** (`frontend-tenant/`), the platform admin uses the **admin app** (`frontend/`).

---

## Quick Start

You need the .NET 10 SDK, Node.js 22.12 or newer with npm, a MongoDB server (local or Atlas), and either a Google Gemini API key or a local Ollama.

1. Create the settings file (an existing one is kept):
   ```bash
   cp -n backend/appsettings.Example.json backend/appsettings.json
   ```
2. Fill in the keys from [Configuration](#configuration-backendappsettingsjson).
3. Start the backend (port 5022):
   ```bash
   cd backend
   dotnet run
   ```
4. In a second terminal, start the admin app, then open `http://localhost:3000` and continue with [First Sign-In](#first-sign-in):
   ```bash
   cd frontend
   npm install
   npm run dev
   ```
5. In a third terminal, start the tenant app for managers and users, then open `http://127.0.0.1:3001`:
   ```bash
   cd frontend-tenant
   npm install
   npm run dev
   ```
   The first account for it comes from [Onboarding a Customer](#onboarding-a-customer).

**Open the admin app as `localhost` and the tenant app as `127.0.0.1`**, never both under the same name: browsers share cookies between all ports of one host name, so each sign-in would end the session of the other app.

---

## Configuration (`backend/appsettings.json`)

The file is ignored by Git because it holds your secrets. Never commit it or paste its values into a chat. You only need to fill in these keys; [`appsettings.Example.json`](backend/appsettings.Example.json) shows all others with their defaults.

| Key | Value | Environment variable instead |
|---|---|---|
| `MongoDbSettings:ConnectionString` | your MongoDB server | `MongoDbSettings__ConnectionString` |
| `JwtSettings:SigningKey` | random value of at least 32 bytes; the backend does not start without it | `JWT_SIGNING_KEY` |
| `BootstrapGodSettings:Email` and `:Password` | the first platform admin; password of 10 to 128 characters | `BOOTSTRAP_GOD_EMAIL`, `BOOTSTRAP_GOD_PASSWORD` |
| `LlmSettings:Gemini:ApiKey` | your Gemini key, used for all tenants | `GEMINI_API_KEY` |

- Create a signing key with `openssl rand -base64 48`. Use a different one for each environment. Changing it later does not sign anybody out.
- `JWT_SIGNING_KEY`, the two `BOOTSTRAP_GOD_` variables and `GEMINI_API_KEY` count only while the setting in the file is empty or still a `YOUR_...` placeholder. Variables written with `__`, such as `MongoDbSettings__DatabaseName`, work for every setting and win over the file.
- To use Ollama, set `LlmSettings:DefaultProvider` to `Ollama`. Without a Gemini key, Ollama is used in any case.
- An `appsettings.json` from before the multi-tenant version needs the sections `JwtSettings` and `BootstrapGodSettings` added.

---

## First Sign-In

1. On the first start, the backend log shows `Created the first god user` ("god" is the internal name of the platform admin role). If it shows `No god user exists` or `God user not created`, correct the `BootstrapGodSettings` and restart.
2. Sign in to the admin app with that email and password.
3. Open the account menu (your initials, top right) and choose **Change password**.
4. Empty `BootstrapGodSettings:Password` in the settings file. Once a platform admin exists, these settings have no effect.

**Lost platform admin password.** There is no reset function. With direct access to the database:

1. Stop the backend.
2. In the `Users` collection, delete the document with `Role` = `god`.
3. Set `BootstrapGodSettings` as for a first start, and start the backend.

Tenants, users and personas are not affected. The new account does not see the old account's own chats.

---

## Roles

| | Platform Admin (`god`) | Manager | User |
|---|:-:|:-:|:-:|
| Signs in to | admin app | tenant app | tenant app |
| Chat and arena | ✓ | ✓ | ✓ |
| Demographics, number of chats, messages and arena questions | ✓ | ✓ | – |
| Token usage, models, chat summaries | ✓ | – | – |
| Create, edit, clone, delete personas | ✓ | ✓ (own workspace) | – |
| See what a persona remembers | ✓ | ✓ | ✓ |
| Delete what a persona remembers | ✓ | all in the workspace | only from own chats |
| Switch packages on and off, manage the team | ✓ (after choosing a tenant) | ✓ | – |
| Manage tenants, limits, and the packages on offer | ✓ | – | – |
| Choose the LLM provider and model | ✓ | – | – |
| See how a persona is compiled (psychological profile, System Prompt, JSON) | ✓ | – | – |

- Neither app accepts the accounts of the other one: it signs them out and says where they belong.
- **Chats** are private to the user who started them. Managers only see how many chats and messages their workspace has. The platform admin's dashboard also shows the token usage of each chat, but not the titles of other users' chats.
- **Memories** are shared: what a persona learns from one user, it remembers with everyone in the same workspace. They never reach another tenant.
- The platform admin chooses where to work in the header of the admin app: **Platform** (global personas) or one customer tenant (amber).

---

## Onboarding a Customer

As the platform admin, in the **Platform Admin** tab of the admin app:

1. **Packages → New Package.** A package is the set of global personas that carry its key as a label. Add personas to it in the Persona Studio (**Add to package...**), then switch **Published** on. The included `starter-pack` is ready to use.
2. **Tenants → New Tenant.** Enter the name, the slug (cannot be changed later), the limits (0 = unlimited), the allowed packages, and the first manager with an initial password. The password is not shown again, so copy it first, pass it on through a safe channel, and ask the manager to change it. Also send the address of the tenant app.

Then the manager signs in to the **tenant app** and:

3. **Switches on the packages** on the **Packages** page. All packages start switched off, so a new workspace has no personas until the manager does this.
4. **Adds the team** on the **Team** page with **Add user**.

A user sees a package persona only while the package is published, allowed for the tenant, and switched on. When one of these ends, existing chats with the persona stay readable, but no new messages can be sent. Package personas are read-only; managers can clone them into an editable copy, which starts without memories.

**Limits:** "Max users" counts active accounts, including managers. "Max custom personas" counts the workspace's own personas, including clones. Lowering a limit only blocks new entries.

**Suspending a tenant** signs out everyone in it and keeps its data. **Deactivating a user** or resetting their password ends their sessions.

---

## Deployment

**Use two host names**, for example `personas.example.com` for the tenant app and `admin.personas.example.com` for the admin app. The session cookie belongs to a host name: two apps under one host name, even on different ports or paths, sign each other out.

**Build**

```bash
dotnet publish backend -c Release -o <output folder>
npm ci --prefix frontend-tenant && npm run build --prefix frontend-tenant      # creates frontend-tenant/dist
npm ci --prefix frontend
VITE_TENANT_APP_URL=https://personas.example.com npm run build --prefix frontend      # creates frontend/dist
```

- `VITE_TENANT_APP_URL` is the address of the tenant app. The admin app links to it when a tenant account tries to sign in there; without it, the message has no link. It is fixed at build time, so a new address needs a new build. Pass it on the command line: `.env` files are ignored by Git and blocked by the commit hook.

- `dotnet publish` copies `appsettings.json` **with your secrets** into the output folder. Do not share or archive that folder or build images from it. On a server, prefer environment variables.
- Start the backend from inside the output folder, otherwise it does not find its prompt templates:
  ```bash
  cd <output folder>
  ASPNETCORE_ENVIRONMENT=Production ASPNETCORE_URLS=http://127.0.0.1:5022 \
    ASPNETCORE_FORWARDEDHEADERS_ENABLED=true dotnet Personalities.Api.dll
  ```
  Do not use `dotnet run` on a server: it starts in Development mode.

**Reverse proxy.** Serve each app under its own HTTPS address and forward `/api` of both to the same backend. Example for nginx (not tested; add your certificates):

```nginx
# /etc/nginx/snippets/personalab.conf, included by both servers
location / { try_files $uri /index.html; }
location = /index.html { add_header Cache-Control "no-cache"; }
location /api/ {
  proxy_pass http://127.0.0.1:5022;
  proxy_set_header Host $host;
  proxy_set_header X-Forwarded-For $remote_addr;
  proxy_set_header X-Forwarded-Proto $scheme;
  proxy_read_timeout 600s;
}
```

```nginx
server {
  listen 443 ssl;
  server_name personas.example.com;
  root /srv/personalab/frontend-tenant/dist;
  include snippets/personalab.conf;
}

server {
  listen 443 ssl;
  server_name admin.personas.example.com;
  root /srv/personalab/frontend/dist;
  include snippets/personalab.conf;
}
```

- `no-cache` for `index.html` makes sure that a reload always gets the newest version of the app.

- `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` lets the backend see the real client address and HTTPS. Without it, all users share one sign-in limit and the session cookie is not marked `Secure`. With it, the backend trusts these headers from anyone, so **only the proxy may reach the backend port**.
- The long timeout is needed because the personas in a group chat answer one after another, each for up to 90 seconds.
- Sign-in attempts and password changes are limited to 10 per minute and address, session refreshes to 60 (`AuthRateLimitSettings`). A whole office behind one address shares them.
- `/api/health` shows that the process runs. It does not check the database.
- Several instances need the same signing key. Rate limits then count per instance, account and tenant changes take up to 15 seconds to reach the others, and dashboards up to 10 minutes.
- `ChatSessions` and `PersonaMemories` can contain personal data. Give the database account access to this database only.

**Not included yet:** LLM usage quotas per tenant (set a budget at your LLM provider), a second platform admin, password reset by email, an audit log, and deleting a tenant.

### Upgrading to the Separate Tenant App

For installations where managers and users still sign in to `frontend/`. The database does not change. Keep this order: both new apps work with the old backend, but the old app does not work with the new backend.

1. Choose the host names, and set up DNS and certificates. We recommend that the tenant app **keeps the existing address**, so customers keep their bookmarks and sessions, and that the admin app gets a new one.
2. Build and deploy both apps.
3. Ask everyone to reload the page.
4. Deploy the backend, at a quiet time.
5. Check: sign in as a manager to the tenant app and as the platform admin to the admin app.

To go back, deploy the previous backend first, then the old app.

What changes for others:

- **API clients** with a manager's or user's account get fewer fields: no tokens, models, durations or chat summaries, and what a persona remembers only from `GET /api/personas/{id}`. `POST /api/chat/sessions/{id}/compact` and `GET /api/status` are only for the platform admin.
- **Open tabs of the old app** break after step 4 until they are reloaded, and lose text that was not sent yet.

### Upgrading from the Single-Tenant Version

1. Stop every running backend and back up the database if you need its data.
2. Add `JwtSettings` and `BootstrapGodSettings` to `appsettings.json`.
3. Start **one** instance. The log shows `Applied one-time MongoDB migration` for `2026-12-multitenant-v1`, `2026-12-multitenant-v1-sessions` and `2026-12-drop-legacy-indexes`. A persona reported as `malformed` stays hidden.
4. Check the result: old personas are global, every old label is a **published** package (personas without a label are in `starter-pack`), and old chats and arena runs belong to the platform admin. Unpublish packages that customers must not get.

Without `BootstrapGodSettings`, chats and arena runs wait: they are moved on the first start that has a platform admin.

**Never start an old version on this database again.** It has no sign-in and would show the data of all tenants. To go back, restore the backup.

Files in `backend/Data/` are no longer used and are not imported.

---

## Tests

```bash
dotnet test backend.Tests --filter "FullyQualifiedName!~GeminiConnectionTests"
```

The backend tests use the MongoDB server from `appsettings.json`, but only temporary databases whose names start with `PersonalitiesTest_`; they empty these afterwards. No LLM is called.

The Gemini connection test makes a real, billed call. Run it only after changing the LLM code or its settings:

```bash
dotnet test backend.Tests --filter "FullyQualifiedName~GeminiConnectionTests"
```

The tests of the tenant app need neither a backend nor a database:

```bash
npm test --prefix frontend-tenant
```

Requests for trying out the API by hand are in [`backend/Personalities.Api.http`](backend/Personalities.Api.http).

---

## Architecture

1. **Backend (`backend/` - .NET 10 Web API + MongoDB)**
   - **Data Model (`Models/`):** Personas consist of `Demographics`, `SocioEconomic` (childhood $\rightarrow$ adulthood financial status), `BigFive` (0-100 sliders), `ValuesAndInterests`, and an extensible `CustomFactors` list. A persona is either global or belongs to one tenant. All classes carry `[BsonIgnoreExtraElements]`, so new fields do not break existing documents.
   - **Sign-In and Tenant Isolation (`Auth/`, `Endpoints/`, `Repositories/`):** Short-lived JWT access tokens with a refresh cookie. Every route requires a permission, and every query on tenant data is limited to the caller's tenant. Response properties marked `[PlatformOnly]` (tokens, models, summaries, compiled prompts) are only sent to the platform admin.
   - **Seeds (`Seeds/`):** `seed-personas.json` and `seed-packages.json` fill a new database **once**; later edits do not change an existing database. `factor-catalog.json` holds the options offered when a persona is created or edited.
   - **Prompts (`Prompts/`):** Markdown templates for the persona identity, the arena, chat turns, and chat summaries. The backend does not start if one is missing.
   - **Persona Compiler (`Services/PersonaCompilerService.cs`):** Creates the psychological profile (`SynthesizedProfile`) and the Markdown System Prompt (`CompiledSystemPromptMd`).
   - **LLM Orchestrator (`Services/LlmOrchestratorService.cs`):** Calls **Google Gemini** (`gemini-3.5-flash`) or **local Ollama** (`hf.co/inclusionAI/Ling-3.0-tiny-GGUF:Q4_K_M`). In the arena all personas answer at the same time; in a group chat one after another.

2. **Tenant app (`frontend-tenant/` - React + TypeScript + Vite + Tailwind CSS + React Router)**
   - The light app for managers and users: chat, arena, personas with what they remember, and for managers an overview, packages, and the team. It shows no tokens, models or other technical data. All colors are design tokens in `src/index.css`.

3. **Admin app (`frontend/` - React + TypeScript + Vite + Tailwind CSS)**
   - The dark app for the platform admin, who works on the global personas or inside one tenant.
   - **Dashboard:** Demographics of the visible personas and token usage of the workspace.
   - **Multi-Persona Arena:** Ask several personas the same open or multiple-choice question and compare their answers, rankings (`1st Choice`, `2nd Choice`), inner monologues, and triggered factors side by side.
   - **Chat:** 1-on-1 and group chats with personas that remember earlier conversations.
   - **Persona Studio:** Adjust all factors of a persona. Shows the compiled `.md` System Prompt and `.json` DNA document in real time.
   - **Workspace Admin:** Packages and team of the chosen tenant.
   - **Platform Admin:** Tenants with their limits, and the packages on offer.

4. **Shared code (`frontend-shared/` - TypeScript without dependencies)**
   - The API client with sign-in and session handling, the API types, and the permissions. Both apps import it as `@shared`. In `types.ts`, `X` is what a tenant gets and `PlatformX` what the platform admin gets; the backend tests compare both with the real answers.

---

## District Persona Generator (Skill)

`.agents/skills/district-persona-generator/` (also visible to Claude Code via `.claude/skills`) generates a varied set of personas from a location such as `Istanbul/Çekmeköy`: it researches the district, designs the cohort, asks for approval, and validates against `factor-catalog.json`. All personas of a set get a group label such as `turkey-istanbul-cekmekoy`, shown as a `#label` chip with a filter in the Persona Pool of the admin app and on the Personas page of the tenant app.

To save the set, run the import command in your own terminal. It asks for your email and password and does not store them:

```bash
python3 .agents/skills/district-persona-generator/scripts/import_personas.py <payload.json> --label turkey-istanbul-cekmekoy
```

- As a manager, you save into your own workspace.
- As the platform admin, choose the target: `--tenant <slug>` for one customer, or `--tenant platform` for global personas. Global personas reach customers through a package whose key equals the label.
- If no backend is running, the command starts one with your `appsettings.json` and leaves it running. `--no-start` prevents this.

---

## Roadmap & TODOs

- [ ] **Long-Term Episodic Memory (RAG & MongoDB Atlas Vector Search):**
  - Personas already keep up to 20 short facts each in every workspace. Next: embed and index past Arena responses so personas can recall their previous answers, life events, and evolving opinions across sessions while keeping core identity in the hybrid `JSON DNA + Compiled Markdown` format.
- [ ] **Arena Session History & Diff Viewer:**
  - Add a dedicated UI panel to browse saved `ArenaSessions` from MongoDB, replay past questions, and compare how a persona's response shifts before and after tweaking their developmental or Big-Five factors.
- [ ] **Multi-Turn Persona Debate & Roundtable Mode:**
  - Allow selected personas to see and respond to each other's arguments in a multi-turn discussion to simulate group dynamics, consensus building, and conflict based on Agreeableness, Extraversion, and Openness scores.
- [ ] **AI-Assisted Persona & Cohort Generator:**
  - Generate complete structured `PersonaCharacter` DNA profiles (or balanced demographic cohorts) from a brief natural-language prompt.
- [ ] **Progressive Streaming (SSE) & Automatic Retry Policy:**
  - Stream each persona card's response independently via Server-Sent Events (SSE) as soon as that persona finishes thinking, rather than waiting for `Task.WhenAll`, and add configurable exponential backoff for transient `503` / `429` LLM rate-limit spikes.
- [ ] **Cohort Analytics & Preference Distribution Charts:**
  - Visualize aggregate option rankings, consensus heatmaps, and correlations between socio-economic/Big-Five traits and decision outcomes when querying larger persona pools.
- [ ] **Export & Evaluation Benchmarks:**
  - Export Arena runs and persona cohorts as `JSON`, `CSV`, or `Markdown` reports for external research and product decision analysis.

---

## License

This project is licensed under the **PolyForm Noncommercial License 1.0.0** — see the [LICENSE](LICENSE) file for full details.

- **Personal, Hobbyist, Academic & Educational Use:** You are free to clone, use, modify, and experiment with this project for personal learning, hobby projects, and non-commercial research.
- **No Commercial Use:** Commercial use, paid SaaS/API offerings, or internal business use by for-profit organizations is strictly prohibited without prior written permission from the author.


