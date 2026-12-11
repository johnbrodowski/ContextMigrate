# ContextMigrate — AI Session Migrator

## What is this?

Your AI chats are scattered across different websites. ContextMigrate saves copies of them to your own computer, so
you have them all in one place.

- **Take your chats with you.** Send them to Claude Code or Codex and carry on there, or load them into LM Studio,
  LibreChat or Open WebUI.
- **No waiting on a data request.** You don't have to ask each company for your data and wait for an email.
- **No plugins, extensions or API keys.** You sign in to each site the way you normally do.
- **Easy to use.** Pick the sites you want, pick a folder, and press Start.
- **Pictures and files too.** Images and attachments in your chats are saved alongside them where the site allows it
  (not yet for Copilot or Perplexity, which are saved as text).
- **Pick and choose.** You can look through your chat list, read a chat, and save only the ones you care about.
- **Run it again any time.** It only fetches what's new or changed.

It works with ChatGPT, Claude, Gemini, Google AI Studio, Grok, DeepSeek, Microsoft Copilot and Perplexity. You'll need Windows. It uses Google Chrome if you have it; if not, click **Update Browsers** under
Settings and it uses the Chromium it downloads.

It goes slowly on purpose, to stay on the sites' good side, so a large history can take a while. If you have a very
big ChatGPT or Claude history, you may be better off downloading the company's official export, which this app can
also import into the same place.

> **Disclaimer.** ContextMigrate is an independent project, not affiliated with or endorsed by OpenAI, Anthropic,
> Google, xAI, DeepSeek, Microsoft, Perplexity or DuckDuckGo. All product names belong to their owners. It reads
> *your own* chats from sites you sign in to, using the same internal web requests those sites make, which are not
> official APIs. Some sites' terms may restrict automated access, so you are responsible for checking and following
> them. The software is provided as is, without warranty (see [LICENSE](LICENSE)).

## Technical overview

ContextMigrate exports chats from ChatGPT, Claude, Gemini, Google AI Studio, Grok, DeepSeek, Copilot and Perplexity to local files, converts them for
[Claude Code, Codex and other apps](#moving-chats-to-claude-code-codex-and-other-apps), and (experimentally) migrates
a conversation from one website to another. It drives a real browser through
Playwright; no API keys are needed.

- **Sign-in.** You sign in yourself, in a browser window with its own persistent profile. The app never asks for your
  password.
- **Export.** Uses your installed Google Chrome, or the downloaded Chromium when Chrome is not installed (some
  sites may refuse to sign in there). Chats are read with the same internal web requests each site makes,
  sent from inside your signed-in page.
- **Background browser.** After you sign in on the Export or Chats page (or in Test chat), the app tries to move the
  login to a headless Chrome so the window can be closed. If a site rejects that, the window reopens and has to stay
  open.
- **Migrate (experimental).** Reads the chat you have open on one site and sends it to another as message text.
  See [How migration works](#how-migration-works).
- **What is stored.** The browser profiles under the app's `ms-playwright/` folder hold your logins. Migrate and
  Test chat can also save session cookies under `creds/`, encrypted for your Windows account (DPAPI). Treat both
  folders as private.

These internal requests are not official APIs, so a site can change them and break a provider until the app is
updated.

## Screenshots

Sample data only — the chats shown are made-up demo chats.

**Export** — pick providers and an output folder, start, or import a provider's official export.

<img src="docs/screenshots/export.png" alt="Export page" width="820">

**Chats** — load a provider's chat list, review a chat's transcript, tick which ones to export.

<img src="docs/screenshots/chats.png" alt="Chats page" width="820">

**Migrate (experimental)** — move a conversation from one provider to another.

> Migration is experimental. Most providers keep a chat's context on their own servers, so past turns can't be
> rebuilt there: the destination only receives them as new message text. Only DuckDuckGo works as expected, because
> its client holds the conversation and sends the whole thing with each message.

<img src="docs/screenshots/migrate.png" alt="Migrate page" width="820">

**Settings** — login profile, migration options, per-provider export pace, and the optional Test chat page.

<img src="docs/screenshots/settings.png" alt="Settings page" width="820">

**Test chat** (debug / development) — hidden unless you tick *Show the Test chat page* under Settings → Developer.

<img src="docs/screenshots/test-chat.png" alt="Test chat page" width="820">

## Layout

| Project | Purpose |
|---|---|
| `ContextMigrate.Core` | Engine: models, persistence, browser session, adapters, conversion, migration |
| `ContextMigrate` | WinForms GUI |
| `ContextMigrate.Cli` | Headless CLI (`contextmigrate`) |
| `ContextMigrate.Tests` | xUnit tests (models, persistence, conversion, registry) |

## One-time setup

```powershell
dotnet build ContextMigrate.slnx
```

**Browser binaries are self-managed — do _not_ run `playwright install`.** Each engine launches a
binary you stage yourself under the app's output folder:

```
<app-output>/ms-playwright/chromium-<rev>/chrome-win/chrome.exe
<app-output>/ms-playwright/firefox-<rev>/firefox/firefox.exe
<app-output>/ms-playwright/webkit-<rev>/Playwright.exe
```

`BrowserSession` resolves the highest staged revision for the chosen engine and passes it as an
explicit `ExecutablePath`. If the binary is missing it fails loudly (it never falls back to a
Playwright install lookup).

To stage or update these binaries, use the GUI **Update Browsers (latest)** button (or
`PlaywrightBrowserUpdater`): it reads Playwright's `browsers.json`, downloads the highest pinned
revision of chromium/firefox/webkit, extracts each into `ms-playwright/<name>-<revision>`, and
removes older revisions.

The **`chrome`** engine is different — it uses your **installed Google Chrome** over CDP (see below),
so it needs no staged binary.

## Run

**GUI:** `dotnet run --project ContextMigrate` — a sidebar with **Export** (pick providers + output folder, Start;
or import a provider's official export), **Chats** (load a provider's chat list, read chats to review them, tick which
to export), **Migrate** and **Settings** (including per-provider *Export pace*: pause, max chats per run, cool-down). A **Test chat** page, for sending a message
to ChatGPT, Claude, Gemini, Grok, DeepSeek, AI Studio or duck.ai, is hidden unless you tick *Show the Test chat page* under Settings → Developer. On the Migrate page,
pick the source, destination and browser engine, then:
1. Click **Migrate**. The source and destination sites open in two windows that share one login profile.
2. In the **source** window, open the conversation to move. Put the **destination** on a new chat. Sign in if asked.
3. Click **Migrate — run now**. Progress shows in the log panel, and the windows close when the run ends.

Settings → Migration options holds the login profile, **Dry run (read + save only)**, **Replay turns** and
**Capture network traffic**. The preamble and trailing prompt are edited on the Migrate page.

**CLI:**
```powershell
# Dry run: read + save, print canonical JSON, send nothing
dotnet run --project ContextMigrate.Cli -- --from chatgpt --to claude --dry-run

# Full migration on a specific engine + named login profile
dotnet run --project ContextMigrate.Cli -- --from chatgpt --to claude --engine firefox --profile work
```

> The command line does not pause for you to choose a conversation: it opens each site and reads at once. Use the
> GUI to move a particular chat.

Migrate platforms: `chatgpt`, `claude`, `gemini`, `grok`, `deepseek`, `aistudio` (Google AI Studio), `duckduckgo`
(destination only). Copilot and Perplexity are export only. Engines: `chromium` (default), `firefox`,
`webkit`, `chrome`. The command line always uses block transplant with the default preamble and trailing prompt.

| Flag | Default | Purpose |
|---|---|---|
| `--engine` | `chromium` | `chromium`/`firefox`/`webkit` = self-managed staged binary; `chrome` = installed Google Chrome via CDP (the staged Chromium if Chrome is absent) |
| `--profile` | `default` | Per-session/user login profile name |
| `--dry-run` | off | Read + save only; print JSON, send nothing |
| `--passthrough` | off | Leave out the role label in front of each message in the context block |
| `--capture-net` | off | Folder for `network.jsonl`, a record of the destination page's send requests |

### Export all chats (for a local RAG)

```powershell
dotnet run --project ContextMigrate.Cli -- --export all --out ./export
dotnet run --project ContextMigrate.Cli -- --export claude --limit 5 --out ./export --include-archived
```

Opens installed Chrome (`chrome` engine, `--profile` login profile), waits for you to sign in, lists
every chat from the site's sidebar API, reads each one, and writes:

| File | Contents |
|---|---|
| `<provider>/<chatId>.json` | Full chat: title, timestamps, messages (with the provider's `raw` object) |
| `index.json` | One row per exported chat (provider, id, title, dates, message count, file) |
| `messages.jsonl` | One message per line, with chat id/title/role/timestamp — load this into your RAG |
| `_lists/<provider>.json` | The saved chat list, so later runs only ask the site for what is new (`--relist` lists everything again) |
| `<provider>/artifacts/<chatId>/` | What the chat produced or attached, as files: code blocks, Claude artifacts, ChatGPT canvas documents, images and downloadable files |

Artifacts are saved during the export, because download links expire. Each chat's JSON lists them under `assets`,
with the reason for any that could not be saved. Chats exported by an older version get them when re-read with
`--force`.

Requests are deliberately slow: a jittered pause (default ~4 s, `--delay-ms N`) before every chat read,
and the export stops a provider after 3 failures in a row (possible rate limit) — re-run later and it
resumes, since finished chats are kept.

Providers: `claude`, `grok`, `chatgpt`, `gemini`, `deepseek`, `aistudio`, `copilot`, `perplexity` (or `all`). Re-runs only re-read chats whose
`updatedAt` changed; `--force` re-reads everything. Long Gemini chats are read page by page (10 turns per request,
the way the web client does when you scroll up), so they take a few extra requests.

**Copilot and Perplexity** (`copilot` is copilot.com): text only, so uploaded and generated files are not
downloaded. Copilot's chat list is read from its chat page; if the site holds more chats than it puts there, the
export logs a warning and the older ones are not listed. The location Copilot stores with each message is not saved.

**Rate limits:** ChatGPT answers HTTP 429 after a couple of hundred reads even at ~5 s pacing (the tool
stops that provider after 3 failures). For large ChatGPT/Claude histories use the provider's own export
instead (Settings → Data controls → Export data; you get an emailed download link):

```powershell
dotnet run --project ContextMigrate.Cli -- --import chatgpt "C:\Downloads\chatgpt-export.zip" --out ./export
dotnet run --project ContextMigrate.Cli -- --import claude  "C:\Downloads\claude-export.zip"  --out ./export
```

It writes the identical layout (and skips chats the browser export already has, unless `--force`).

**Grok:** its security ties the login to the open browser, so the sign-in does not survive a restart —
sign in each run and **leave the Chrome window open until the export finishes** (the tool keeps it open for
the whole run and only closes it at the end).

### Convert exported chats for other apps

```powershell
dotnet run --project ContextMigrate.Cli -- --convert all --out ./export
dotnet run --project ContextMigrate.Cli -- --convert chatgpt --out ./export
```

Also available on the **Export** page under **Convert for other apps**. Reads already-exported chats from `--out` and writes new files under `<out>/_converted/<format>/` (it never writes into another app's data folder):

| Format | Output | Loads into / where to put it |
|---|---|---|
| `lmstudio` | `<createdAtMs>.conversation.json` (one per chat) | **LM Studio** — copy into LM Studio's conversations folder (`%USERPROFILE%\.lmstudio\conversations\`; older installs use `%USERPROFILE%\.cache\lm-studio\conversations\`). |
| `chatgpt` | `conversations.json` (all chats) | **LibreChat** (Settings → Data → Import conversations), **Open WebUI** (Settings → Data Controls → Import Chats), or ContextMigrate (`--import chatgpt`). |
| `claudecode` | `<uuid>.jsonl` (one per chat) | **Claude Code** (`claude --resume <path-to-file.jsonl>` or copy into `~/.claude/projects/<project-slug>/`) and **Codex CLI** (copy into `~/.claude/projects/<project-slug>/`, then run Codex's import — Codex picks up the 50 most recently modified `.jsonl` files within the last 30 days whose `cwd` exists). |

> **Note:** The LM Studio and Claude Code formats are internal to those apps and may change in future releases.

### Login profiles

Each engine keeps its login state in its own persistent profile, namespaced by profile name:

```
<app-output>/ms-playwright/pw-profile/<engine>/<profileName>/
```

You log into each platform once per `(engine, profile)` combination; that profile is reused on
later runs. Profiles are engine-specific by design — they are never shared across engines.

### Login-locked platforms (use the `chrome` engine)

Some platforms block automated-browser logins outright: **Grok** (x.ai is behind Cloudflare) and
**Gemini** and **Google AI Studio** (Google refuses sign-in with "this browser or app may not be secure"). A
Playwright-*launched* browser — even with fingerprint reduction — gets stopped at the login step.

The **`chrome`** engine solves this: it starts your **installed Google Chrome** as an ordinary
process (a debugging port + a dedicated `--user-data-dir`, but **no** automation flags), then
attaches over CDP. Because Chrome wasn't launched as automation, `navigator.webdriver` is false and
it's indistinguishable from you opening Chrome yourself — so you can log in normally, and the tool
then drives read/inject. Pick **chrome** in the GUI/CLI for Grok and Gemini. (Requires Google
Chrome installed; the profile lives at `ms-playwright/pw-profile/chrome/<profileName>`.)

## Capturing a provider's DOM (for selector tuning)

When a platform changes its UI — or for the adapters whose selectors are still best-effort
(Gemini, Grok) — use the GUI **Capture DOM** button to snapshot the live page instead of guessing:

1. Pick the **Source** platform, **Engine**, and **Profile**, then click **Capture DOM (open source)**.
2. The provider opens in your logged-in profile. Log in if needed and have a short conversation.
3. Click **Capture DOM (save & close)**.

Artifacts are written to `<app-output>/captures/<provider>-<timestamp>/`:

| File | Contents |
|---|---|
| `dom.html` | The live rendered DOM (`page.content()`) |
| `domtree.json` | Structured DOM-walk — tag / id / class / text / attributes / bounds / children |
| `probe.json` | Each adapter selector (`UserMessage`, `AssistantMessage`, `InputField`, `SendButton`, …), how many elements it matched, and sample text |

The probe's match counts show at a glance whether the current selectors hit the real DOM, making
it straightforward to correct an adapter's `PlatformSelectors`.

## How migration works

There are two ways to move a chat: into an app on your computer, or from one website to another.

### Moving chats to Claude Code, Codex and other apps

This works from your exported files, with no browser:

1. Export the chats (**Export** or **Chats** page).
2. On the **Export** page, under **Convert for other apps**, pick **Claude Code** and press **Convert**.
3. The files appear in `_converted\claudecode` inside your output folder.

- **Claude Code:** run `claude --resume <path-to-file.jsonl>` to carry on a chat.
- **Codex:** copy the files into `~/.claude/projects/<project-slug>/`, then run Codex's import of Claude Code
  sessions. It takes at most the 50 most recent, from the last 30 days.

LM Studio, LibreChat and Open WebUI work the same way; see
[Convert exported chats for other apps](#convert-exported-chats-for-other-apps).

### Website to website (experimental)

This is the **Migrate** page. It does not recreate the chat on the destination: the destination receives the old
conversation as new message text from you.

`Read → Save → Send → (review & send)`

1. **Read** the conversation open in the source window.
2. **Save** it as canonical JSON under `<exe>/sessions/`.
3. **Send** it to the destination.

#### Reading and sending

Each site can be reached through the page itself (reading the screen, typing into the chat box) or through the
site's internal web requests. If the first way fails, the other is tried when there is one.

| Platform | Reading (source) | Sending (destination) |
|---|---|---|
| ChatGPT | Page | Page |
| Claude | Requests, then page | Page, then requests |
| Gemini | Page | Page, then requests |
| Grok | Requests, then page | Page, then requests |
| DeepSeek | Requests, then page | Page |
| Google AI Studio | Requests, then page | Page |
| DuckDuckGo (duck.ai) | Not supported | Requests, made from inside the duck.ai page |

The log shows which way was used. The order can be forced through the app's local HTTP control server
(`POST /config` with `transport` set to `auto`, `dom` or `api`).

#### Block transplant (default)

1. **Preamble** — tells the destination to take what follows as context, not to answer it line by line.
2. **Context block** — the whole prior conversation, with each message labelled by role, as one message.
3. **Trailing prompt** — typed into the chat box but **not sent**, so you can check what arrived and press Send.

When sending goes through the page, the preamble and context block are two messages, with a reply to each. When it
goes through requests (always the case for DuckDuckGo), they are joined into one message and there is no trailing
prompt. For DuckDuckGo the exchange does not go through the chat box; its reply is printed in the app's log.

The preamble and trailing prompt are editable on the Migrate page and accept `{source}` and `{destination}`.

#### Replay turns

Tick **Replay turns** to send only your original messages, one at a time, letting the destination write its own
reply to each. The source's original answers are not carried over. This needs sending through the page: through
requests, your messages are joined into one.

#### Privacy

The saved sessions hold your chat text. With **Capture network traffic** on, the app also writes `network.jsonl`
and a full HAR file under `captures/`, which can contain cookies and tokens. Keep both folders private.

Each platform is an `IPlatformAdapter` with its own page selectors. When a site changes its layout, reading or
typing through the page can break until that adapter is updated.

## Local control server

The GUI starts a small HTTP server on `localhost:8765` for scripting with `curl`. It accepts only loopback
requests and rejects anything that carries a browser `Origin` header, so web pages cannot drive it.

## License

[MIT](LICENSE). Third-party packages are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
