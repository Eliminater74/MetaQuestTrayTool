# PureFusion VR — optional AI integration (Bring Your Own Key)

Planning only (2026-11-30). **Nothing here is implemented**: no provider calls, no credentials, no model, no network
code, no AI dependency in the tray. Back to [README](README.md) · [MASTER-ROADMAP](MASTER-ROADMAP.md). Resource rules:
[../../RESOURCE-EFFICIENCY.md](../../RESOURCE-EFFICIENCY.md). Privilege rules: [../../PRIVILEGED-BRIDGE.md](../../PRIVILEGED-BRIDGE.md).

Items: PFVR-026 (provider architecture), PFVR-027 (Provider Setup Center), PFVR-028 (free-only mode and spending
controls), PFVR-029 (local and LAN inference), PFVR-030 (hardware and performance profile), PFVR-031 (AI-assisted
optimization and diagnostics), PFVR-032 (credentials and privacy). All `PLANNED` or `RESEARCH`; none is scheduled.

## Objectives

- **Optional and off by default.** Every existing feature keeps working without AI; nothing in the tray depends on it.
- **Bring Your Own Key.** The user brings an API key (or a local endpoint). No PureFusion account, no subscription, no
  PureFusion server in the request path.
- **No continuous requests.** AI runs when the user asks (or on an explicit, visible schedule the user set up), never
  in a background loop. Disabled AI makes zero network requests.
- **Small footprint.** The AI module is an optional module (module lifecycle, RESOURCE-EFFICIENCY.md): nothing is loaded
  until it is enabled and used; local inference runs out of process. No AI package in the always-running core (a
  regression test checks the tray project).
- **Free, inexpensive paid and local options**, behind one provider-independent interface.

## PFVR-026 · Provider-independent architecture
- **Priority / Status:** P3 · PLANNED.
- **Design:** `IAiProvider` (capabilities: text, structured output, context size, streaming; `TestConnection`,
  `Complete(request, budget, cancellation)`), one adapter per API family (Gemini, OpenAI-compatible — which also covers
  OpenRouter, Groq, DeepSeek, xAI, LM Studio, Ollama's OpenAI endpoint and custom endpoints — Anthropic, others as
  needed). Requests are plain data built by the application, never by the model; responses are parsed into typed,
  validated results.
- **Candidate providers** (candidates only; availability, terms, pricing, regional eligibility and API documentation
  must be verified from the official sources when implementation starts): Google Gemini, OpenRouter, Groq, OpenAI,
  Anthropic Claude, Meta Muse / Meta Model API, DeepSeek, xAI Grok, Ollama, LM Studio, compatible custom endpoints.
  **Google Gemini's free tier is to be evaluated as the recommended starting option for ordinary users.**
- **No hard-coded model names or prices in requirements.** A versioned provider catalog (below) holds them, is dated,
  and is updated with the application.
- **Execution:** an optional module, activated on use; HTTP through one client with timeouts, retries with back-off for
  transient errors only, and cancellation. Unelevated always: the AI module never runs in, or talks to, the elevated
  process except through the bridge's existing allowlist (it gets no new operations for AI).
- **Acceptance:** with AI disabled, no AI assembly is loaded and a fake HTTP handler sees zero requests; enabling,
  using and disabling it returns the tray's resources to the disabled baseline (HW-037 method).

## PFVR-027 · AI Provider Setup Center
- **Priority / Status:** P3 · PLANNED.
- **For beginners:** per provider, step by step — official account creation link, official API key page, billing and
  subscription information, pricing page, free-tier description and its limits, model choice with a plain-language
  description, privacy and data-use terms, a **Test connection** button, key replacement and removal, and
  troubleshooting for common errors (invalid key, no billing set up, quota or rate limit reached, region not supported,
  model retired).
- **Must say clearly:** an ordinary chat subscription (for example a consumer AI app plan) usually does **not** include
  API access; API usage is billed separately by most providers.
- **One centralized catalog** (`ai-providers.json` or similar, versioned, with a "checked on" date per entry) holds
  every URL, free-tier note and model list. No provider URL is scattered through the UI code. Links open in the user's
  browser; the application never scrapes provider sites.

## PFVR-028 · Free-only mode and spending controls
- **Priority / Status:** P3 · PLANNED.
- **Free-only mode** (default when a provider has a free tier): never falls back to a paid model; when the free quota
  is exhausted the request fails with that explanation.
- **Paid inference** only after explicit consent per provider, recorded with the date.
- **Application-side limits:** requests per day, estimated tokens per request and per day, optional estimated spend per
  month from the catalog's published prices; quota and usage shown where the provider reports them.
- **Conservative when unknown:** if price or quota information is missing, treat the model as paid and require consent.
- **Honest:** the UI states that these limits only control what this application sends; they do not cap charges made
  elsewhere with the same key. Recommend provider-side budget alerts and a dedicated key.

## PFVR-029 · Local and LAN inference
- **Priority / Status:** P4 · RESEARCH.
- Optional connection to local or LAN-hosted servers (Ollama, LM Studio, OpenAI-compatible endpoints). Recommend running
  them on **another computer** so inference does not compete with PCVR rendering.
- Never start, download or load a local model automatically, and never onto the gaming GPU without the user choosing it.
  Show that a local model on this PC competes for VRAM and CPU.
- LAN endpoints: explicit address, HTTPS or a clear warning for plain HTTP on the local network; no discovery scanning.

## PFVR-030 · Hardware and performance profile
- **Priority / Status:** P3 · PLANNED (inventory and telemetry first, without AI).
- A locally stored profile built by non-AI code: CPU, GPU, system memory and VRAM, driver versions, Windows version,
  network configuration (adapter type, link speed, Wi-Fi band — no SSIDs or addresses), headset model, firmware,
  supported codecs and refresh rates, available measurements, active PCVR provider and runtime, game-specific
  performance history from the shared telemetry and benchmark history.
- Works and is useful without AI (Hardware Analyzer, PCVR Doctor). Kept locally by default.
- An AI request receives only the fields relevant to the question and only after the user approves what is sent (a
  preview of the exact payload).

## PFVR-031 · AI-assisted optimization and diagnostics
- **Priority / Status:** P4 · RESEARCH.
- **Possible uses:** hardware-specific recommendations, game-profile suggestions, bottleneck identification from
  measured data, network troubleshooting, driver and firmware regression analysis, comparisons with earlier sessions,
  PCVR Doctor explanations, headset resource analysis (PFVR-033), rollback to a supported earlier configuration, and
  optional in-headset voice interaction (with the voice module, also optional).
- **The AI is an advisor, never an administrator agent.** Its output is a proposal in a typed schema (setting names and
  values from the application's own catalog). Deterministic application code validates every proposal against the
  same rules as a manual change (ranges, provider and headset capability, session state, Observe Only, thermal policy),
  shows it to the user, and applies an approved change only through the existing services — and through the privileged
  bridge's allowlist when Administrator is needed.
- **Never exposed to AI:** arbitrary PowerShell or command lines, launching arbitrary executables, unrestricted
  registry access, unrestricted ADB shell, file paths, custom command fields, settings import, the updater, or any new
  bridge operation. A model that asks for one gets a refusal, not a capability.
- **Acceptance:** every proposal type has a validator with tests that reject out-of-range, unknown and unsafe values;
  no code path applies model output without validation and user approval.

## PFVR-032 · Credentials and privacy
- **Priority / Status:** P2 (when implementation starts) · PLANNED.
- API keys stored with Windows protection for the current user (DPAPI / Windows Credential Manager), never in
  `settings.json`, never in logs (redaction test), never in support bundles (support-bundle test), never in ordinary
  settings export or import, never on the command line of a companion process.
- Diagnostic uploads only by the user, after a preview; data minimization by default (no serials, SSIDs, IPs, user
  paths, account names — the existing `SensitiveIdentifiers` redaction applies); hardware history stays local.
- Explicit approval for any submission that contains logs or diagnostics. Per-provider privacy terms are linked from
  the Setup Center.
- The AI module stays unloaded and makes no request when AI is disabled.

## Dependencies and order

After: the first SteamVR menu, native Meta integration and the headset resource analyzer (development order in the
owner's roadmap). Needs: module lifecycle (RES-004, done), shared telemetry (RES-005, started), hardware profile
(PFVR-030), PCVR Doctor checks (PFVR-016). Licences of any SDK must be reviewed (PFVR-021); prefer plain HTTPS clients
over vendor SDKs to keep the module small.
