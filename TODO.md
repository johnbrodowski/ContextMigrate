# TODO

Working list for ContextMigrate. Check items off as they land; add follow-ups as discovered.

## Now
- [ ] **Chat export for local RAG** — built (`--export`, `--import`). Remaining: ChatGPT stopped at 224/2563 by HTTP 429 → get the rest via the official export + `--import chatgpt` (untested on a real file); re-check Grok against the 54-chat account;
      ChatGPT read cursor if long chats truncate.
- [ ] **Google AI Studio export** (user mostly uses AI Studio, not gemini.google.com): chats exist only where the
      autosave toggle was on, saved to Drive ("Google AI Studio" folder, extensionless JSON files per community
      reports). Next: get one sample file, then write a Drive-file → per-chat JSON converter (no scraping).
- [ ] **Re-run Grok→Gemini with "Replay turns" checked** to get the alternating back-and-forth
      (destination answers each user turn). Compare against block transplant and decide the default.
- [ ] **Chunk very long context blocks** if a platform truncates a single large message (transplant
      sends the whole conversation as one message; no chunking yet).

- [ ] **Manual: prove ChatGPT → Claude round trip** on Chromium (README's "proven" path) once
      logged in. This is the real end-to-end test of the automation layer.
- [ ] **Manual: live engine smoke** — launch each engine (Chromium/Firefox/WebKit) once, log in,
      confirm the per-engine profile dir is created under
      `ms-playwright/pw-profile/<engine>/<profileName>`.

## Anti-bot / login
- [ ] **Test the `chrome` (CDP) engine for Grok + Gemini.** Playwright-launched Chromium/Firefox
      were blocked at the login layer (Cloudflare / Google "browser may not be secure"); WebKit
      didn't render. The Chrome-over-CDP engine starts your real Chrome clean — log in normally and
      capture. This is the expected path for the login-locked platforms.
- [ ] If the Playwright CDN host (`playwright-verizon.azureedge.net`) is stale, update the base URL
      in `PlaywrightBrowserUpdater` (constructor arg) — chrome-for-testing host is current.

## Browser binaries / CLI
- [ ] Self-managed binaries are staged only in the **GUI** output (`bin/Debug/net10.0-windows/
      ms-playwright`). The **CLI** runs from its own output dir and has no `ms-playwright` —
      so CLI runs currently can't resolve a binary. Decide: copy/stage binaries into the CLI
      output, point both at a shared `ms-playwright`, or treat the GUI as the only entry point.

## Adapters (selectors)
- [ ] **Verify Gemini generation-done detection** mid-stream: `WaitForResponseAsync` keys off
      `.send-button`'s `aria-disabled`; confirm that flag actually toggles during/after generation
      (capture mid-response). Send button selector itself is now verified.
- [ ] **Grok inject end-to-end:** read selectors verified; confirm injecting into the ProseMirror
      contenteditable + Enter actually sends (FillAsync on contenteditable).
- [ ] **Read fidelity — strip UI prefixes:** Gemini user text arrives as `"You said  …"`, Grok
      assistant text as `"Thought for Ns …"`. Strip these (per-adapter on read, or in MessageConverter)
      so migrated copies are clean.

## Housekeeping
- [ ] Existing top-level `ms-playwright/pw-profile` is the old mixed Chromium+Firefox profile and
      is no longer used by the nested layout — remove it once the new layout is confirmed working.

## Done
- [x] Per-turn replay mode (user turns only; destination answers each) with GUI toggle.
- [x] Block-transplant migration (preamble + context block + unsent trailing prompt); editable in GUI.
- [x] `FillInputAsync` (fill without send) across all adapters; Grok injection switched to ProseMirror pattern.
- [x] Gemini selectors verified from live captures: read (`.query-text`, `.model-response-text`,
      `div.ql-editor`) already correct; send button fixed to `.send-button` (custom gem-icon-button).
- [x] Grok read selectors verified + fixed from a live capture (data-testid roles, ProseMirror input).
- [x] Chrome-over-CDP engine (`chrome`) for login-locked platforms.
- [x] `PlaywrightBrowserUpdater` ported — highest revision + replace existing; GUI "Update Browsers".
- [x] DOM-walk (`domtree.json`) folded into capture (from PlaywrightDomMapper).
- [x] In-app DOM capture + selector probe (`DomCapture`, GUI "Capture DOM" button).
- [x] Switchable browser engine (Chromium/Firefox/WebKit), engine selectable from CLI + GUI.
- [x] Self-managed `ExecutablePath` resolution from `ms-playwright/<name>-<revision>` (no install).
- [x] Per-session/user persistent profiles nested under engine.
- [x] Unit tests for executable-path resolution + profile-dir nesting.
