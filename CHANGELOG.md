# Changelog

All notable changes to ContextMigrate are documented here.
Format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/); this project aims to
follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Fixed
- Test chat: the Session row no longer appears in reverse order. Settings: "DeepSeek" and "AI Studio" are spelled
  properly in *Export pace*.

### Added
- **Convert exported chats for other apps (`--convert <lmstudio|chatgpt|claudecode|all>` and GUI Export page).**
  Reads already-exported chats from the export folder (`ChatConverters`) and writes under `<out>/_converted/<format>/`
  (never into another app's data folder): **LM Studio** (`<createdAtMs>.conversation.json` per chat), **ChatGPT format**
  (single `conversations.json` accepted by LibreChat, Open WebUI and ContextMigrate's `OfficialExportImporter`), and
  **Claude Code** (deterministic `<uuid>.jsonl` per chat for `claude --resume <path>` and Codex CLI's external-agent
  session importer).
- **Export works without Google Chrome.** When Chrome is not installed, Export, Chats, Test chat and the `chrome`
  engine start the downloaded Chromium (**Update Browsers**) the same way. Installed Chrome is still used when present.
- **Microsoft Copilot and Perplexity export.** Both are on the Export and Chats pages and in `--export`. Copilot
  (copilot.com): chat list from the `/chat` page, messages from `/chat/conversation/{id}`; the location Copilot stores
  with each message is not saved. Perplexity: `list_ask_threads` + `/rest/thread/{slug}`. Text only for now: uploaded
  and generated files from these two are not downloaded. Export only; neither is a Migrate source or destination.
- **Saved chat lists: re-listing only fetches what is new.** The first listing of a provider is saved to
  `<out>/_lists/<provider>.json`. Later listings (Export and the Chats page) page from the newest chat and stop as soon as
  a page ends in chats already saved with the same update time, then merge. New chats and old chats with new messages
  both sort to the top, so both are caught; a 2,000-chat account costs one or two list requests instead of ~20.
  *Force* (GUI) or `--relist` / `--force` (CLI) re-lists everything (also drops chats deleted on the site).
- **Images and files are exported with each chat** to `<out>/<provider>/<chatId>_files/`, with a manifest in the chat
  JSON (`assets`: message index, kind, source, local file, or the error). ChatGPT generated images, uploads and code
  interpreter files (`files/download`, `interpreter/download`); Claude uploads and created files (`/mnt/user-data/outputs`);
  Grok generated images and attachments (`assets.grok.com`, `/rest/assets`); Gemini image URLs; AI Studio inline media.
  DeepSeek uploads are listed by name and id only (no download route). Chats exported earlier get their files on the
  next run from the saved chat file, without re-reading the chat — except image-only messages, which older exports
  dropped (below): those chats need one re-read (*Force*) to get their generated images. `--no-assets` (CLI) turns it off.
- **Test chat works for every provider.** ChatGPT, Claude, DeepSeek and AI Studio join duck.ai, Gemini and Grok:
  `LivePageChat` drives the session's logged-in Chrome profile (`<provider>-<session>`), sends through the site's composer
  and reads the reply back with the provider's export reader. ChatGPT and Gemini adapters now extract conversation ids.
- Image-only messages (a ChatGPT image generation, a Grok image reply, a file-only upload) are no longer dropped from
  exports; they appear as e.g. `[generated image]` with the full provider JSON kept.
- **DeepSeek (`deepseek`) and Google AI Studio (`aistudio`) providers**, mapped from `HARs/`. Export lists and reads
  every chat in-page (DeepSeek `fetch_page` + `history_messages` with the page's bearer token, following the active
  edit/regenerate branch; AI Studio `ListPrompts` + `ResolveDriveResource` with a SAPISIDHASH header). Migration reads
  use the same API when the URL names a chat and fall back to the DOM; sends are DOM-only (DeepSeek's send needs a
  proof-of-work, AI Studio's generation call is not captured). DOM selectors are best-effort. Export page checkboxes.
- README screenshots of every GUI page (`docs/screenshots/`, demo data only).
- **GUI: Chats page — review and pick what to export.** Load a provider's chat list, filter it, and see each chat's
  status (new / changed / read / exported). Selecting a chat shows its transcript: from disk when already exported,
  otherwise via **Read this chat** (one paced request; the read is kept, so exporting it later makes no second request).
  Tick chats (or *Tick new & changed*) and **Export ticked**. *Show exported* browses what is on disk with no browser.
- **GUI: per-provider export pace** (Settings → Export pace, saved to `%LOCALAPPDATA%ContextMigrateexport-settings.json`):
  pause between chats (floor 2 s), a **max chats per run**, and a mandatory **cool-down** before that provider is read
  again (persists across restarts). ChatGPT defaults to 12 s / 100 chats / 60 min; the others to 4 s, no cap. This replaces
  the single pause field on the Export page.
- Core: `ExportSettings` / `ProviderPace`, `ExportOptions.MaxReads`, `ChatExportRunner.OpenProviderAsync / ReadChatAsync /
  ExportChatsAsync` (export a chosen set; chats already read are written without another request), and `ChatExportWriter.Entries / Has / TryRead`.
- The GUI now keeps one Chrome session open across Export and Chats (status and a *Close browser* button in the sidebar).
  Caps and cool-downs apply in the GUI only; the `--export` CLI still takes `--delay-ms` / `--limit` and no cool-down.

### Changed
- **GUI redesigned**: flat, sidebar-driven layout (Export / Migrate / Settings) with a dark log panel and a thin
  progress bar replacing the tab strip. New **Export** page runs the same engine as `--export` (provider checkboxes,
  output folder, limit, pause ≥ 2 s, include-archived / re-read, Start/Stop) and `--import` (official ChatGPT/Claude
  downloads). The **Test chat** page is kept for debugging but hidden behind *Settings → Developer → Show the Test chat
  page* (off by default). All existing control names and the HTTP control surface are unchanged.

### Fixed
- **Gemini export now reads whole long chats.** `hNvQHb` is cursor-paged (10 turns per call, newest first; the
  response's `payload[1]` is the cursor for the next older page, null on the last). The exporter follows it with a
  1.5 s pause between pages instead of stopping at 50 turns. Found from a HAR of a long chat scrolled to the top.

### Added
- **`contextmigrate --import <chatgpt|claude> <zip|folder|conversations.json> [--out dir] [--force]`: import a
  provider's own "export your data" download into the same export layout** (`<provider>/<id>.json`,
  `index.json`, `messages.jsonl`) — no browser, no network, no rate limits. Motivated by ChatGPT answering
  HTTP 429 after ~224 of 2,563 chats on the browser path. Reads the .zip directly (all
  `conversations*.json` shards, streamed), an extracted folder, or a single file. ChatGPT: epoch-second
  times, `mapping` tree followed from `current_node` (or the last-child path when absent), same parser as the
  browser export. Claude: `chat_messages` with `sender`/`text` or content blocks, same parser as the browser
  reader. An import never overwrites a browser-exported chat that is as new (2 s tolerance) unless `--force`.
  Formats are community-documented (neither OpenAI nor Anthropic publishes a schema); covered by
  fixture tests, **not yet run on a real export file**. Grok and Gemini are not importable yet: the Grok
  sources disagree (zip vs single json; `messages`/`role` vs `responses`/`sender`) and Google's My Activity
  schema says nothing about how Gemini prompts/replies are stored — a real sample file is needed for each.
- **Bulk chat export for a local RAG: `contextmigrate --export <claude|grok|chatgpt|gemini|all>`.** Replays
  each site's own sidebar-list and open-chat requests from inside the logged-in Chrome page (endpoints
  taken from sanitized HARs; map in `captures/EXPORT-ENDPOINTS.md`) and writes, under `--out` (default
  `./export`): `<provider>/<chatId>.json` (full fidelity, incl. provider `raw` per message and the list
  item as `listing`), `index.json` (one row per chat, merged across runs), and `messages.jsonl` (one
  message per line — `id`, `provider`, `chatId`, `chatTitle`, `role`, `content`, `timestamp`, … — rebuilt
  from all chat files for RAG ingestion). Re-runs skip chats whose `updatedAt` is unchanged (`--force` to
  re-read); `--include-archived`, `--limit N`, `--profile` supported. **Throttled to protect real
  accounts:** jittered pause (default ~4 s, `--delay-ms`) before every chat read, ~1.5 s between list
  pages, and a provider run stops after 3 consecutive failures instead of hammering a rate-limited site. New `ContextMigrate.Core/Export/`
  (`IChatExporter`, `ChatExportRunner`, `ChatExportWriter`, one exporter per provider) + `ChatExportTests`.
  Verified live: Claude, ChatGPT, Gemini, Grok (Grok checked against a fresh account with one chat; its
  sign-in probe requires a non-empty chat list because grok.com also serves guests, and a chat with no
  turns yet exports as 0 messages instead of failing). Grok's login does not persist across browser
  restarts, so its Chrome window must stay open (and be signed in) for the whole export. **Known gap:** Gemini returns at most 50
  turns per read and the capture doesn't show how older turns load — such chats log a WARNING and are
  truncated until a HAR of a scrolled long chat is captured. duck.ai is not exported (browser-local
  history; no account).

- **duck.ai in the Test Chat tab routes through the standalone ProxyPool app with anonymity selection
  and proxy rotation.** A **"Use proxy (ProxyPool)"** checkbox + an **anonymity dropdown**
  (Mixed / Anon / Non-anon) + a **"Change proxy"** button (shown only for duck.ai). On Connect, when
  "Use proxy" is on, ContextMigrate asks the ProxyPool **control API** (default `127.0.0.1:8899`,
  override host:port via `CONTEXTMIGRATE_PROXY_API`) for one concrete proxy matching the selected
  anonymity, and routes duck.ai through it (`— using <anon> proxy <addr>`). It **never falls back to a
  direct connection** while "Use proxy" is checked: if the app is unreachable or no proxy matches, it
  refuses to connect and says so. **Rotation:** sends auto-rotate to the next proxy on failure (up to a
  few proxies) and **Change proxy** swaps manually; both report the burned proxy to the pool so it
  rotates away. New `DuckAIChat`/`DuckAIClient(IWebProxy)` constructors route every request through a
  fixed proxy; new `ProxyPoolControl` client wraps the control API. SOCKS proxies are used directly;
  set `CONTEXTMIGRATE_PROXY_HTTPSONLY=1` to restrict to HTTP/HTTPS-CONNECT proxies if needed.

### Fixed
- **CLI build break: restored the missing `ContextMigrate.Core` `<ProjectReference>`** in
  `ContextMigrate.Cli.csproj` (it had been deleted, so every `ContextMigrate.*` type was unresolved and
  the CLI — and thus `--duck-ask`/`--gemini-har-ask` verbs — could not build).
- **duck.ai free model `gpt-5-mini` retired → 404; switched the free default to `tinfoil/gpt-oss-120b`.**
  A captured duck.ai HAR shows the live site now sends `model:"tinfoil/gpt-oss-120b"` on the free tier;
  posting the old `gpt-5-mini` to `/duckchat/v1/chat` returns **404** (unknown model) even after a valid
  VQD handshake. Updated the default in `DuckDuckGoApiClient._activeModel`, removed `gpt-5-mini` from
  `AvailableModels`, and updated the mirror defaults (`DuckDuckGoApiSender.Model`, `Form1.Http.cs`,
  `Form1.Designer.cs` chat-model textbox, `DuckInPagePrototype`). Verified end-to-end: handshake →
  `/chat` 200 → streamed reply (a `418` challenge re-issue is re-solved and retried automatically).

### Verified
- **Browser-free duck.ai handshake confirmed against a real HAR.** The `x-vqd-hash-1` request header on a
  successful `/duckchat/v1/chat` POST is base64-JSON `{server_hashes, client_hashes, signals, meta}` — the
  *solved* form — while `/duckchat/v1/status` returns the obfuscated JS challenge in the same header. Our
  `VqdJsSolver` + `AssembleVqdToken` output matches the HAR structure exactly (meta `v:"4"`,
  `origin:"https://duck.ai"`, `stack` referencing `entry.duckai.<hash>.js`). **Known gap:** the Jint solver
  is intermittent — some challenge variants probe element-level `innerHTML`/`querySelectorAll('*')` on a
  created `<div>`, which the headless-browser shim in `VqdJsSolver.BrowserPrelude` does not implement, so
  those solves return null and init fails. Robustness fix tracked separately.

### Changed
- **ProxyPool project reference repointed** from the retired `ChatFreePT\ProxyPool` copy to the active
  `..\..\ProxyPool` working-tree copy (`ContextMigrate.Core.csproj`).
- **Grok conversation reads now go through the live page (in-page fetch), not raw HttpClient.**
  `GrokApiReader` gained an in-page branch (mirroring `ClaudeApiReader`): when a live grok.com page is
  available it fetches `…/conversations/{id}/response-node` (GET) and `…/load-responses` (POST) via the
  browser's own `fetch`, inheriting cookies + TLS fingerprint so it clears Cloudflare. The HttpClient path
  remains as a credential-only fallback. `CanServe` now accepts a live page in addition to harvested
  credentials. Verified live with a new `--grok-read [conversationId]` CLI verb (read a 4-turn
  conversation into canonical messages, roles and text exact). Removed the unused `GrokInPage` scaffolding.

### Verified
- **Grok's internal API is anti-bot-gated per-endpoint, not globally.** From a logged-in grok.com page, a
  plain in-page `fetch` (carrying no `x-statsig-id`) succeeds on the read endpoints — `GET /rest/user-settings`,
  `GET …/conversations`, `GET …/response-node`, and even `POST …/load-responses` all return 200 — but the
  chat-**generation** POSTs (`…/conversations/new`, `…/{id}/responses`) return **403 "Request rejected by
  anti-bot rules."** Grok stamps a per-request, client-generated `x-statsig-id` on every REST call via a
  higher-level client wrapper (not a `window.fetch` monkeypatch — `fetchNative:false` there is Sentry
  instrumentation), so a direct in-page `fetch` can read but cannot generate. **Conclusion:** Grok *read*
  (migration source) works in-page; Grok *send* (destination) stays on the DOM composer (`GrokAdapter`).
  A pure browser-free (no-page) Grok client is not feasible without reproducing the statsig signer.

### Added
- **Grok is now usable in the Test Chat tab (multi-turn).** New `GrokChat` client. Grok can't be
  browser-free (its chat-generation POSTs are anti-bot-gated — see the Verified note), so `GrokChat` drives
  a live, logged-in grok.com page from a persistent Chrome profile keyed by session name (`grok-{session}`,
  the same profile the "Log in & save session" button logs into): it **sends** through grok's own composer
  (which mints the required `x-statsig-id`) and **reads the reply back** over the in-page `GrokApiReader`
  (`response-node` + `load-responses`), polling until the streamed reply stabilizes. Wired into
  `Form1.Chat.cs` alongside duck.ai and Gemini (provider dropdown + session switching).
- **Gemini is now usable in the Test Chat tab (browser-free, multi-turn).** New `GeminiChat` send+receive
  client authenticates with a stored session's cookies, scrapes the `at/bl/f.sid` tokens, drives
  `StreamGenerate`, parses the model's reply (`payload[4][0][1][0]`, taking the last streamed candidate),
  and chains `c_/r_/rc_` across turns. Reply-parser verified live and locked by `GeminiResponseTests`.
- **Multiple login sessions per provider, with switching (Test Chat tab).** `SessionCredentialStore` now
  stores named sessions (`{provider}.{session}.creds`, legacy single files surface as `default`) with an
  active-session pointer (`active-sessions.json`); added `ListSessions`/`Load(provider,session)`/`Delete`/
  `Get|SetActiveSession`. The chat tab gained a **Session** dropdown + **"Log in & save session…"** button
  that opens a one-off Chrome (CDP) to log into an account and harvests its cookies under a chosen name —
  so you can keep e.g. a throwaway "free" account alongside your "paid" one and switch between them without
  risking the main account. Back-compatible: existing harvest/migration paths keep using the `default`
  session.

### Verified
- **Headless (browser-free) Gemini send works on a free consumer account.** Replaying a fresh
  `gemini.google.com` HAR's cookies through the existing `GeminiApiSender` (new `--gemini-har-ask` CLI)
  confirmed the server accepts the **short-form `f.req`**: cookie-only auth (no `SAPISIDHASH`), the
  `/app` token scrape (`SNlM0e`/`cfb2h`/`FdrFJe`) still resolves, and the ~2400-char server-minted blob
  token + `x-goog-ext-*-jspb` headers the live web client sends are **not required** — `StreamGenerate`
  minted conversation ids and processed the turn. The long-standing "VERIFY LIVE" comments are resolved.

### Added
- **`contextmigrate --gemini-har-ask <file.har> "<msg>"` CLI command.** Loads the session cookies from a
  captured HAR and runs the headless `GeminiApiSender`, reporting whether the short-form payload was
  accepted (conversation ids returned) or rejected — a reusable browser-free verification harness.

### Changed
- **VQD challenge is now solved by *executing* the obfuscated JavaScript in Jint, not by regex.**
  New `VqdJsSolver` runs the base64 `(async function(){…})()` challenge inside a headless-browser shim
  (`window`/`document`/`navigator`/DOM prototype chain tuned so a clean Chrome's checks evaluate exactly as
  the real browser would), then reads `server_hashes`, the raw `client_hashes` `[UA, domProbe, botProbe]`,
  and `meta` straight out of the resolved object. `DuckAIClient.SolveVqdChallenge` uses this as the primary
  path (SHA-256s the raw client hashes and attaches the wrapper-only `origin`/`stack`/`duration` meta), and
  falls back to the previous regex solver if execution fails. This is robust to the probe code changing
  shape between challenges — e.g. one challenge measures DOM geometry, another checks
  `class extends Array`, `instanceof HTMLDivElement`, and `Object.isSealed(Math)` — where the old approach
  relied on the net probe sums (`seed+12`/`seed+0`) staying coincidentally constant. Verified live via
  `contextmigrate --duck-ask` (HTTP 200, real reply) and a unit test against a captured challenge fixture
  (`VqdJsSolverTests`).

### Fixed
- **Headless (browser-free) duck.ai now works end-to-end — the VQD 418 wall is solved.** The challenge's
  two fingerprint probes are `String(seed + map(Number).reduce(+, 0xSEED))`; a genuine browser yields a
  CONSTANT sum for each — the element/DOM probe `seed + 12` (every `> 0` element check passes) and the bot
  probe `seed + 0` (a clean browser trips no automation checks). So `client_hashes` =
  `[sha256(UA), sha256(domSeed+12), sha256(botSeed+0)]` with the two reduce-seeds taken in source order.
  Derived by brute-forcing `sha256(str(n))` against a live browser's `client_hashes` from a HAR (constant
  across challenges). `DuckAIClient.SolveVqdChallenge` now extracts both seeds and applies the constants,
  replacing the stale `innerHTML.length × querySelectorAll.length` DOM model. The headless client returns a
  real reply with no browser — verified via `contextmigrate --duck-ask "…"` (HTTP 200).
- **Headless duck.ai chat payload (was a silent 400).** `DuckAIClient.SendChatRequestAsync` serialized the
  whole body with `JsonNamingPolicy.CamelCase`, which lowercased the `toolChoice` keys
  (`NewsSearch`→`newsSearch`) the server requires PascalCase, and the body lacked `reasoningEffort`,
  `canDelegateImageGeneration`, and `canUseWebSearch`. `toolChoice` is now a `Dictionary<string,bool>`
  (dictionary keys aren't transformed by the naming policy) and the three fields were added — matching a
  live browser HAR. The headless send now advances past 400 to the VQD fingerprint stage (418).

### Added
- **`contextmigrate --duck-ask "<message>"` CLI command.** Runs the browser-free `DuckAIChat` headless
  client and prints its full debug trace + the reply (or the failure), for diffing the headless request
  against a browser HAR without the GUI.
- **"Test Chat" tab is now fully browser-free.** It drives duck.ai through the headless `DuckAIChat` client
  (VQD handshake over HttpClient, proxy-pool capable) — no Chromium. "Connect" initializes the session,
  then each turn sends through the custom API with multi-turn history kept client-side.
- **"Test Chat" tab — in-app send/receive harness for the custom APIs.** A third tab on the main form
  (`Form1.Chat.cs`) with a provider dropdown (the API-capable platforms), a model box, an "Open chat
  window" button, a transcript pane, and an input box (Enter sends). It opens its own browser window for
  the provider and sends turns through the in-page custom API, keeping the running history so it's a real
  multi-turn chat. **duck.ai is fully wired** (its reply is parsed and shown); other custom-API providers
  are send-only here until their transports surface a reply. Removed a stray untracked `Form1.Http.resx`
  (VS default-template cruft) that collided on the manifest resource name once a second `Form1.*` partial
  was added.
- **Interactive duck.ai send/receive over the custom API (`POST /duck/ask`).** duck.ai's in-page reply
  (streamed as SSE) is now **parsed and returned** instead of discarded — `DuckInPage.SendAsync` returns
  the assembled assistant text, and the migrate path logs it (`[duckduckgo] reply (N chars): …`) so you
  can see duck actually answered. A new control-surface route sends one turn and returns the reply:
  `POST /duck/ask {"message":"…"}` for a single user turn, or `{"messages":[{"role","content"},…],"model"?}`
  to pre-fill role-tagged context with the user turn last (assistant turns are mapped to duck's
  `{content:'', parts:[…]}` shape) — i.e. a normal chat-API loop backed by the custom transport. Requires
  an open duck.ai window (`POST /open {"to":"duckduckgo"}`). `DuckInPage` is now `public` so the GUI can
  call it directly.

### Fixed
- **DuckDuckGo (duck.ai) in-page send restored after the duck.ai domain split.** duck.ai moved off
  `duckduckgo.com` to its own domain; the chat SPA, challenge bundle, and `__DDG_BE_VERSION__` global now
  live at `https://duck.ai/` **root** (not the `/duckchat/v1/` API path). `DuckDuckGoAdapter` now targets
  `UrlMatch: "duck.ai"` / `HomeUrl: "https://duck.ai/"`, and `DuckInPage`'s chat payload was realigned to
  the current bundle (`reasoningEffort: low`, `canUseWebSearch: null`, new `x-ddg-journey-id` header).
  Verified live end-to-end (full migration into duckduckgo, `/duckchat/v1/chat` → 200). The browser's new
  `durableStream` RSA-keypair block is **not** required — a turn without it is accepted.

### Added
- **Outgoing API messages now surface in the debug log for every provider.** `ChatContext` gained an
  optional `Diagnostic` sink, which `MigrationEngine` wires to its `Progress`/`Report` channel (the same
  path that already feeds `Form1.Log`). A new `ApiHttp.Combine(chat, ctx, provider)` overload echoes the
  exact combined turn being sent (count + length + text) to that sink; **Grok**, **Gemini**, **Claude**,
  and **DuckDuckGo** senders all route their send path through it, so the message each provider receives
  is visible in the GUI/CLI log. `DuckDuckGoApiSender`'s headless fallback additionally subscribes the
  `DuckAIChat` client's `OnDebugOutput`/`OnError` events for per-step VQD/handshake diagnostics. Log-only
  — progress reports use `Total = 0` so the progress bar is untouched.
- **Dual-transport foundation (Stage 1) — Playwright + API behind automatic failover.** New
  `ContextMigrate.Core/Transports/` layer: `IChatReader`/`IChatSender` contracts, `DomReader`/
  `DomSender` wrapping the existing `IPlatformAdapter`s (no DOM logic rewritten), and `ResilientReader`/
  `ResilientSender` that try a preferred transport and fall back on a `TransportException` (cancellation
  and a user-closed window propagate instead of failing over), reporting the active path.
  `TransportRegistry` parallels `PlatformRegistry` and today registers only the DOM transport; the
  standalone-API clients (Stage 3/4) slot in behind the same failover. Pure foundation — not yet wired
  into the engine (deferred until the first API client lands so failover is meaningful); covered by 8
  new failover unit tests.
- **Session credential store (Stage 2).** `SessionCredentialStore` harvests cookies + the exact
  browser User-Agent (+ optional provider page-tokens) from a logged-in Playwright session and persists
  them per-provider, **DPAPI-encrypted at rest** (Windows `CurrentUser`), so the API transport can run
  later with no live browser (the "replaces the browser" mechanism). `SessionCredentials.IsUsable`
  gates on presence + age. Round-trip covered by tests (50 total, all green).
- **Standalone API transports + engine wiring (Stages 3–5).** Browser-free API clients reverse-engineered
  from the captured HARs: **Grok** (`/responses`), **Gemini** (`StreamGenerate`, positional `f.req` +
  page-token scrape), and **Claude** (create conversation + `/completion`) as `IChatSender`s; **Grok**
  and **Claude** also as `IChatReader`s. **ChatGPT stays Playwright-only** (its sentinel proof-of-work
  makes a standalone client impractical). All API ops are wrapped so any failure (network, HTTP, parse,
  timeout) becomes a `TransportException` and **fails over to DOM** — DOM is the always-working baseline.
  `MigrationEngine` now sends through the resilient transport (DOM drives the page exactly as before; the
  API path joins when credentials + preference allow); the GUI harvests credentials on session open and
  passes the chosen transport; the HTTP control surface gains `transport` on `/config` (`auto|dom|api`)
  and reports the active transport, the destination's available transports, and which providers have
  harvested credentials in `/status`. Reverse-engineered request shapes are locked by unit tests (59
  total, all green); the live API calls need validation against a logged-in session and are marked
  VERIFY-LIVE in code.
- **HTTP control surface — drive the GUI over curl.** The app now starts a loopback-only
  `HttpListener` (default `http://localhost:8765/`) that maps curl-friendly routes onto the existing
  button flows, so a running instance can be scripted. No migration/capture logic is duplicated — each
  command applies config and triggers the same `btnMigrate`/`btnCapture`/`btnUpdateBrowsers` actions,
  preserving the two-phase open→run semantics; disabled buttons naturally reject overlapping runs, and
  `/cancel` reuses the dispose path (clean stop via the closed-window handling above). Every response
  is the canonical `{ok, action, data, error}` envelope. Routes: `GET /ping`, `GET /platforms`,
  `GET /status`, `GET /log?n=`, `POST /config`, `POST /open`, `POST /migrate`, `POST /cancel`,
  `POST /capture/open`, `POST /capture/save`, `POST /browsers/update`. Port via
  `CTXMIGRATE_HTTP_PORT`; disable with `CTXMIGRATE_HTTP=off`. Loopback prefixes are exempt from the
  Windows URL-ACL requirement, so no admin/`netsh` reservation is needed. New files
  `HttpControlServer.cs` and `Form1.Http.cs`; `Form1.Log()` now also feeds a recent-log ring buffer
  that `/status` and `/log` read back.
- **Source reads now go through the transport layer and preserve the provider's full data (no thinning).**
  The engine previously read the source by DOM-scraping only (`source.ReadMessagesAsync`), capturing just
  role + rendered text. It now reads through `ResilientReader`: under `Auto` it **prefers the API** (which
  returns the complete conversation) and falls back to DOM when there's no conversation id/credentials or
  the API fails. `Message` gained an optional `Raw` (`JsonElement`) that holds the provider's **entire
  response object verbatim** — tokens, `model`, `createTime`, chunks, search results, the nested metadata —
  and `Timestamp` is now populated from the source. `GrokApiReader` and `ClaudeApiReader` fill both;
  adapters expose `ExtractConversationId(url)` (Grok, Claude) so the API reader can locate the conversation
  from the open page; `Form1` passes harvested **source** credentials too. Verified live: a Grok source
  read logs `(via Api transport)` and the saved session JSON carries all 38 Grok fields per message
  (≈58 KB vs ≈3 KB for the old DOM-thinned files). DOM-only providers (ChatGPT, Gemini-as-source) are
  unaffected — they read via DOM and leave `Raw` null.
- **`/config` now also sets `preamble` and `trailingPrompt`** (the migration's lead-in message and the
  unsent prompt left in the destination box), so the full migration — providers, transport, engine,
  profile, flags, *and* prompt text — is scriptable over curl with no GUI interaction. Both are echoed
  back in the `/config` snapshot. Note: parameterless POSTs (`/open`, `/migrate`, `/cancel`) must send a
  body (`-d '{}'`) or http.sys rejects them with `411 Length Required` before they reach the app.

### Fixed
- **DuckDuckGo headless `/chat`: three verified request-fidelity bugs fixed by live token diffing
  (418 still open — see below).** Drove the real `DuckAIClient` end-to-end against duck.ai and decoded the
  rejected `x-vqd-hash-1` against the HAR's accepted one, slot by slot. The token core (`server_hashes`,
  `challenge_id`, `stack`/webpack hash) was already correct; the failures were in fields the server
  independently recomputes:
  1. **UA version** — `ChromeUserAgent` and `sec-ch-ua` advertised Chrome/131 and v120 while the live
     browser is uniformly 149; unified both to 149 (byte-exact with the HAR).
  2. **UA hash mismatch** — the solver fed `client_hashes[0]` from `DefaultRequestHeaders.TryGetValues
     ("User-Agent")`, whose raw enumerator re-emits the UA *space-stripped* (`Mozilla/5.0(Windows…`),
     hashing to a value the server can't reproduce. The wire sends the clean typed-header form, so the
     solver now hashes the `ChromeUserAgent` constant directly — `client_hashes[0]` now equals the
     server's `sha256(User-Agent)` (verified: `+dnl/Hqe…`).
  3. **Missing `x-fe-version`** — `ExtractFeVersion`'s regex looked for `__DDG_BE_VERSION__ = "…"` literals
     that exist only in the JS bundle (assigned at runtime via `getAttribute`), never in the page HTML. The
     values actually live as `data-version-tag` / `data-version-sha` attributes on the root `<html>`
     element; reading those now yields the exact accepted header
     (`serp_20260616_095454_ET-c692a62…`). Header was previously omitted entirely.

  **Remaining blocker:** after all three fixes, every server-recomputable field matches the browser but
  `/chat` still returns 418. The last divergence is `client_hashes[1]`/`[2]` — the DOM-fingerprint and
  bot-detection results, which a headless `HttpClient` computes as `sha256("0")` / base-only because it has
  no real DOM, iframe, or `navigator` to fingerprint. The challenge is deterministic, so the server can
  validate these against what a genuine Chrome produces. Reproducing them headlessly is not a localized fix;
  the robust path is to run the VQD solve (or the whole `/chat`) inside the live Playwright page, the same
  in-page pattern already used for Claude's Cloudflare bypass.
- **Claude API read AND send now work through Cloudflare via in-page fetch (verified live).** A raw
  HttpClient request to `claude.ai/api/...` is met by Cloudflare's "Just a moment…" 403 (the `cf_clearance`
  cookie is bound to the browser's TLS/JA3 fingerprint, which `HttpClient` can't reproduce). New
- **Claude API read AND send now work through Cloudflare via in-page fetch (verified live).** A raw
  HttpClient request to `claude.ai/api/...` is met by Cloudflare's "Just a moment…" 403 (the `cf_clearance`
  cookie is bound to the browser's TLS/JA3 fingerprint, which `HttpClient` can't reproduce). New
  `InPageApi.GetAsync`/`PostJsonAsync` run the request with `fetch(..., {credentials:'include'})` from
  **inside the logged-in Playwright page**, so it inherits the real browser's cookies, session, and
  fingerprint and sails through. `ClaudeApiReader` and `ClaudeApiSender` both prefer the in-page path when a
  live page is available (headless HttpClient remains the no-browser fallback). Verified live: a 21-message
  Claude conversation read `(via Api transport)` with full per-message metadata (the raw HttpClient path had
  403'd; the DOM scrape saw only 2 rendered turns), and a grok→claude `transport=api` send created the
  conversation + completion `(via Api transport)` with no 403 and no DOM fallback.
- **Gemini API send no longer false-flags a login wall (now verified working live).** `GeminiApiSender`
  fetches `/app` to scrape the `SNlM0e`/`cfb2h`/`FdrFJe` tokens, but that page is *always* `text/html` —
  and `ApiHttp.EnsureUsableAsync` rejected *any* `text/html` 200 as a "login/Cloudflare wall," so the
  token scrape could never succeed even with a fully logged-in session. `EnsureUsableAsync` gained an
  `allowHtml` flag (default false, so the JSON endpoints are unchanged); the `/app` fetch passes
  `allowHtml: true` and auth is judged by whether the tokens scrape out. Also added the **`x-same-domain: 1`**
  header to the `StreamGenerate` POST — the HAR shows every browser boq POST carries it and the endpoint
  authenticates by **cookies only (no `SAPISIDHASH`)**, so this was the last missing piece. Verified live:
  Grok→Gemini `transport=api` now logs `(via Api transport)` and returns a real conversation id instead of
  falling back to DOM.
- **Gemini DOM injection no longer hangs the full timeout after a successful send (the migration-killer).**
  `GeminiAdapter.WaitForResponseAsync` waited for the send button's `aria-disabled` to flip back to
  `!= 'true'` — but that flag is *also* set whenever the input box is empty (the resting state right
  after sending), so it never flips and the wait burned the entire 120 s before failing, even though
  Gemini had already answered (confirmed by two `200` `StreamGenerate` responses in the HAR). Replaced
  with a content-based signal: capture the answer count before sending, then wait for a *new*
  `.model-response-text` whose text stops growing for ~2 s. UI-agnostic and resilient to Gemini's
  frequent markup changes.
- **API auth cookies are sent verbatim instead of being percent-mangled.** `ApiHttp.CreateClient`
  re-encoded every cookie value via `Uri.EscapeDataString(Uri.UnescapeDataString(v))`, turning the `/`,
  `=`, `:` in Google `SAPISID`/`APISID`/`COMPASS`/`NID` (and Cloudflare `cf_clearance`) cookies into
  `%2F`/`%3D`/`%3A` — invalidating the session so the API path saw a logged-out page. Now sent raw, with
  a quoted-value fallback for the rare reserved delimiter and a skip only for genuinely unusable cookies.
- **Grok API read now uses the real two-step protocol.** The reader posted `{"pageSize":1000}` to
  `load-responses`, which the endpoint does not accept. It now fetches `/{id}/response-node` for the
  ordered response ids, then posts `{"responseIds":[…]}` to `load-responses`, and emits messages in
  conversation (tree) order. Verified against the captured `response-node` + `load-responses` pair.
- **Gemini API `f.req` shape corrected to the captured layout.** The conversation slot is now the real
  10-element array (`[c_,r_,rc_,null×6,""]`, empty strings for a new chat) instead of a 3-element stub,
  and the fabricated `null,null,null,[],1` tail was dropped. The sender also sends the `Origin` header,
  verifies the response carries a conversation id (a `200` without one now fails over to DOM instead of
  reporting a false success), and the `c_`/`r_` id regexes no longer mis-match inside `rc_`. The live
  web client appends a per-request signed token that cannot be reproduced offline — VERIFY LIVE.
- **Claude API org resolution prefers a chat-capable org.** Falling back to the first org from
  `/api/organizations` can pick an API/console-only org that cannot create chats; resolution now prefers
  an org whose `capabilities` include `"chat"`. The reader also restricts message text to `type:"text"`
  content blocks (skipping thinking/tool blocks) and requests the full read params.
- **`Origin` header added to all standalone API POSTs** (Grok/Gemini/Claude) — every captured browser
  POST carried it and these endpoints validate it for CSRF.
- **Failover errors are no longer swallowed — the failing transport's reason now surfaces.** When a
  preferred transport (e.g. the Gemini API) threw and the resilient sender/reader fell back to the next,
  only the *last* transport's exception was rethrown; the earlier failure (the actual diagnostic) was
  discarded. `ResilientSender`/`ResilientReader` now raise a new `OnFailover(kind, error)` callback before
  each fallback, and `MigrationEngine` reports it to the migration log
  (`"<dest> Api transport failed: <reason> — falling back…"`). This is the only place the API error is
  observable: the standalone API transports use a raw `HttpClient`, so their requests never appear in the
  Playwright HAR/netcap captures. Covered by a new failover-reporting unit test.
- **Closing a browser window mid-run no longer surfaces a raw error.** A closed source/destination
  window (or browser) during a migration is now caught as the expected stop it is — the engine
  returns a clean `MigrationResult` ("The destination window was closed before the run finished —
  stopped cleanly", plus the count of requests captured first), instead of throwing Playwright's
  `Target page, context or browser has been closed`. Detection is centralized in
  `MigrationEngine.IsPageClosedError`; the GUI routes every catch through a single `LogError` helper
  that prints a human line for closes/cancellations and suppresses benign close errors during
  teardown. Network-capture teardown is also now exception-safe.
- **`network.jsonl` is written without a UTF-8 BOM**, so each line parses as plain JSON.
- **Gemini `SendButton` corrected** from a text-present capture: the send control is a custom
  `<gem-icon-button>`, so `button.send-button` never matched — changed to `.send-button` (which also
  carries the `aria-disabled` generation flag). Read selectors confirmed already correct.
- **Grok adapter selectors corrected** from a live DOM capture: roles now use
  `data-testid="user-message"` / `data-testid="assistant-message"` (were non-matching
  `.items-end`/`.items-start`), and the input targets the real ProseMirror
  `div[contenteditable="true"][role="textbox"]` instead of Grok's hidden mirror `<textarea>`.
- Capture no longer crashes on deeply nested pages (e.g. Grok). The DOM-walk now serializes to a
  string inside the page (`JSON.stringify`) instead of returning a nested object, avoiding
  Playwright's protocol deserialization depth limit (MaxDepth 64) — "The maximum configured depth
  of 64 has been exceeded … Path: $.result".

### Changed
- **GUI reorganized into tabs.** The single flat form is now a **Migrate** tab (source/destination/
  engine, Migrate + Capture DOM buttons, preamble/trailing) and a **Settings** tab (profile, Dry run,
  Replay turns, Capture network traffic, Update Browsers). The progress bar and log stay docked below
  the tabs, visible from either tab. Fixes the checkbox labels overlapping on the old single row.

### Added
- **Network capture (wire tap)** — opt-in via the **Settings** tab "Capture network traffic" checkbox
  (GUI), `--capture-net <dir>` (CLI), or `MigrationOptions.NetworkCaptureDirectory`. Records the
  **destination page's** outbound send-RPC traffic during injection (method, URL, headers, raw POST
  body) to `network.jsonl`, one JSON object per line. Used to inspect what a provider's own front-end
  actually sends on submit — i.e. whether the request body carries only the new user turn or the whole
  conversation array. Off by default; no behavioral change when unset. (`Capture/NetworkCapture.cs`;
  GUI writes to `captures/netcap-<dest>-<timestamp>/`.)
- **Per-turn replay mode** (GUI "Replay turns" checkbox) — replays only the original **user** turns,
  one at a time, letting the destination generate its own replies for a real back-and-forth. (A chat
  UI can't author the original assistant turns, so the block-transplant default sends the whole
  transcript as one context message instead.)
- **Two-window migrate with a pause** — the GUI Migrate button is now two steps: it opens the
  **source** and **destination** in separate windows (shared login profile), so you navigate the
  source window to the exact conversation (and the destination to the target chat), then click
  **"Migrate — run now"** to read + transplant. `BrowserSession.GetOrOpenWindowAsync` opens a real
  window (falls back to a tab); `MigrationEngine.RunOnPagesAsync` runs against pre-opened pages.
- **Block-transplant migration model** (`MigrationMode.BlockTransplant`, now the default) — instead
  of replaying each message as its own turn (which made the destination reply to every line), it
  sends a framing **preamble**, then the whole prior conversation as one **context block**, then
  leaves a **trailing prompt UNSENT** in the destination's input box for the user to review and send.
  Editable preamble/trailing fields in the GUI (defaults from `MigrationRoutine`, with
  `{source}`/`{destination}` placeholders). Old behavior remains as `MigrationMode.PerTurnReplay`.
- `IPlatformAdapter.FillInputAsync` — fills the composer without sending (used for the trailing
  prompt); `InjectMessageAsync` is now fill + send built on it.
- `MessageConverter.ToContextBlock` and `MigrationRoutine` (default templates + placeholder fill).
- **Chrome-over-CDP engine** (`BrowserEngine.Chrome`) — starts the user's installed Google Chrome
  clean (debugging port, dedicated `--user-data-dir`, no automation flags) and attaches over CDP.
  Gets past login-layer anti-automation (Cloudflare for x.ai/Grok, Google's "browser may not be
  secure" for Gemini) that blocks a Playwright-launched browser. Selectable in GUI/CLI as `chrome`.
- **`PlaywrightBrowserUpdater`** — downloads self-managed browser binaries (no `playwright install`).
  For chromium/firefox/webkit it fetches the highest revision Playwright pins, extracts to
  `ms-playwright/<name>-<revision>`, and prunes older revisions (replace existing). GUI
  "Update Browsers (latest)" button.
- **In-app DOM capture** (`DomCapture`) — snapshots the live rendered DOM of a logged-in provider
  page (`dom.html`), a structured DOM-walk (`domtree.json`: tag/id/class/text/attributes/bounds/
  children, ported from PlaywrightDomMapper), plus a **selector probe** (`probe.json`): for each
  adapter selector, how many elements it matched and sample text. GUI "Capture DOM" toggle button
  opens the selected source provider in the chosen engine/profile, then writes artifacts to
  `captures/<provider>-<timestamp>/`. Used to verify/tune adapter selectors (notably Grok/Gemini).
- `BrowserEngine` enum (`Chromium`, `Firefox`, `Webkit`) — selectable browser engine.
- `BrowserSession.ResolveExecutablePath` / `ResolveProfileDirectory` — pure, unit-tested helpers
  that locate the self-managed browser binary and the per-engine/per-profile directory.
- `MigrationOptions.Engine` and `MigrationOptions.ProfileName`.
- CLI flags `--engine chromium|firefox|webkit` and `--profile <name>`.
- GUI engine dropdown and profile textbox.
- `BrowserSessionTests` — covers executable-path resolution (highest revision, headless-shell
  exclusion, missing-binary/missing-root errors) and profile-dir nesting.
- Project docs: `CHANGELOG.md`, `TODO.md`.

### Changed
- Grok composer injection now uses the `EditorScripts` innerHTML pattern (it's ProseMirror, like
  Claude — a plain fill is ignored).
- `BrowserSession` reduces automation fingerprints: Chromium launches with
  `--disable-blink-features=AutomationControlled` and ignores `--enable-automation`, and all engines
  get a `navigator.webdriver` mask. Mitigates X/Grok serving a bot-challenge HTML page that breaks
  their login JS (the "Unexpected token '<' … is not valid JSON" error).
- `BrowserSession.LaunchAsync` now takes `(BrowserEngine engine, string? profileName,
  string? explicitProfileDir, bool headless)` and launches a **self-managed** binary from
  `ms-playwright/<name>-<revision>` via an explicit `ExecutablePath` — `playwright install` is
  never used or required.
- Persistent profiles moved to a per-engine/per-session layout:
  `ms-playwright/pw-profile/<engine>/<profileName>` (replaces the single `browser-profile` dir,
  which mixed engine state).
- `MigrationEngine.MigrateAsync` passes engine + profile through to `BrowserSession`.
- `ContextMigrate.csproj` excludes `OldProject/**` (reference-only code) from compilation.
- README setup no longer instructs `playwright install`; documents self-managed binaries,
  `--engine`/`--profile`, and the profile layout.
