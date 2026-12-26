---
name: extend-persona-factors
description: >-
  Use this skill when adding new character traits, socio-economic/developmental
  factors, psychological sliders, or custom factor templates to PersonaLab across
  the external JSON catalogs, .NET backend, MongoDB schema, PersonaCompilerService,
  and React Studio UI.
---

# Extending Persona Factors Skill

This skill provides the standard workflow for adding new character development factors to **PersonaLab** while preserving backward compatibility in MongoDB, keeping seed/catalog data externalized, and maintaining 100% semantic LLM reasoning.

---

## Decision: Dynamic Template vs. Core Schema Field

Before modifying C# classes, decide which extension mechanism fits the request:

1. **Option A — Dynamic Factor Template (Preferred for domain/lifestyle traits):**
   - If the new factor is a selectable attribute (e.g., *Political Stance*, *Risk Tolerance*, *Media Consumption Habit*, *Childhood Experience*), add an entry to `extensibleFactorTemplates` in `backend/Seeds/factor-catalog.json`.
   - Zero C# schema changes are needed: `PersonaCharacter.CustomFactors` stores it in MongoDB, `PersonaCompilerService` automatically injects it into `backend/Prompts/system-prompt-template.md`, and the React Studio UI renders it automatically as a preset button.
2. **Option B — Core Section Property (For primary structural sections):**
   - If the user wants a dedicated first-class field or slider inside `DemographicsSection`, `SocioEconomicSection`, `BigFiveSection`, or `ValuesAndInterestsSection`, follow the steps below.

---

## Step-by-Step Procedure (Core Schema Extension)

### Step 1: Update C# Models & External Factor Catalog
1. Add the property to the appropriate section class in `backend/Models/PersonaModels.cs` with a sensible English default value so existing MongoDB documents deserialize cleanly.
2. A field inside an existing section needs nothing else. A new **top-level** field must also be added to `PersonaInput` in the same file, including its `ApplyTo` and `CopyOf`; otherwise it is silently dropped when a persona is saved or cloned. Never add ownership fields (`Scope`, `TenantId`, `CreatedByUserId`, `SourceTemplatePersonaId`) or memories there: clients must not set them.
3. Ensure `[BsonIgnoreExtraElements]` remains on every model class.
4. If the field uses dropdown options, add the option list property to `FactorCatalogResponse` in `backend/Models/ArenaModels.cs` and populate its values in `backend/Seeds/factor-catalog.json`.
5. If applicable, update initial persona definitions in `backend/Seeds/seed-personas.json` (never hardcode persona data inside C# code). Seeds fill a new database once; editing the file does not change an existing one.

### Step 2: Update the Prompt Template & Compiler
1. Add the corresponding placeholder to `backend/Prompts/system-prompt-template.md` and bind it in `backend/Services/PersonaCompilerService.cs`.
2. **CRITICAL GUARDRAIL:** Frame the factor as a *psychological/developmental trait* of the character, **NEVER** as a hardcoded `if/else` rule that dictates specific answers to specific questions.

### Step 3: Update TypeScript Types & Studio UI (`frontend-shared/types.ts` & `App.tsx`)
1. Add the field to the matching interface in `frontend-shared/types.ts` and `DEFAULT_NEW_PERSONA` in `frontend/src/App.tsx`.
2. Render the input control (dropdown, slider, or tag selector) in the Studio tab of `frontend/src/App.tsx`, inside the `fieldset` that disables the form for read-only personas.
3. Keep the `useEffect` for `/api/personas/preview-compile` restricted to `if (activeTab !== 'studio') return;` and to editable personas of callers with `personas:inspect` (`if (!canInspectPersonas || !canEditCurrent) return;`). Never show compiled output (`SynthesizedProfile`, `CompiledSystemPromptMd`) to tenants.

### Step 4: Verification
1. Build the backend:
   ```bash
   export DOTNET_CLI_HOME=/tmp && dotnet build backend --no-restore
   ```
2. Build the frontend:
   ```bash
   npm run build --prefix frontend
   ```
3. Run the backend tests. They use temporary `PersonalitiesTest_` databases and call no LLM; never drop the filter, because the Gemini test makes a real, billed call:
   ```bash
   dotnet test backend.Tests --filter "FullyQualifiedName!~GeminiConnectionTests"
   ```
