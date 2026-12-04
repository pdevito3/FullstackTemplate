---
name: verify-fullstack-template
description: Launches the FullstackTemplate stack (Aspire, server, BFF, React SPA) in isolation, drives the web UI in a real Chromium as a user does, and saves screenshots, ARIA snapshots, traces, and network logs as proof. Use to prove that a change works in the real app, to reproduce a bug end to end before a fix, or to check a feature in the feature map.
---

# Verify FullstackTemplate

The primary surface is the React SPA in a browser. All browser traffic goes through the Vite dev server to the BFF (`/bff/*`, `/api/*`, `/signin-oidc`). With `--preview`, the browser talks to the BFF directly, because the BFF serves the build. See [Production build](#production-build). The BFF holds the tokens and calls the server with a JWT. Login uses ZeroFactor by default. ZeroFactor is [0factor](https://github.com/c4l3b/0factor), a mock OIDC provider that runs in the stack. Its login page lists the users (`admin@example.com` and `user@example.com`), and one click signs in. To test an interaction with a real IdP, start the stack with `--auth-provider <Name>`. `login()` supports `ZeroFactor` and `DuendeDemo`. For another provider, drive its login form from `frontend/e2e/idps/<name>.json`.

Other surfaces, not in the feature map yet:

- Swagger UI on the server at `<server https URL>/swagger`. The Playwright spec `frontend/e2e/auth-flows.spec.ts` drives it. This spec runs against the provider of the stack, usually Keycloak. To run it, start a stack with `AuthProvider=Keycloak` (not `launch.sh`), and run `pnpm test:e2e:stack` in `frontend`. See the "E2E tests" section of `docs/authentication.md`.
- The JSON API (`/api/v1/users`, `/api/v1/tenants`). It has no UI. Call it through the BFF from a logged-in page with `fetch` and the `X-CSRF: 1` header.

All helpers are in `.agents/skills/verify-fullstack-template/scripts/`. Run them from the checkout root. Below, `$S` means that directory:

```bash
S=.agents/skills/verify-fullstack-template
```

## Isolation

- `launch.sh` always starts an `--isolated` stack: random ports, an empty database, and a copy of the user secrets. A stack in another worktree does not conflict.
- Each checkout can run one stack for its AppHost path. If a stack runs for this checkout and this skill did not start it, `launch.sh` stops with an error. Do not drive that stack and do not stop it. It belongs to the user. Ask the user, or work in a git worktree.
- Each recipe run gets a new Chromium context. No cookies or `localStorage` carry over between recipes.
- Each recipe run gets the database of the run before it. `browse.mjs` puts back the rows that a recipe wrote, and it restarts the server to clear its cache. See [Data](#data).
- If you use `--auth-provider DuendeDemo`, the IdP is shared and public. Use only the demo users. Do not change data on it.

## Launch

1. Start the stack. The command blocks until `server`, `bff`, and `webfrontend` are healthy and an anonymous `GET /api/v1/users/me` gets the 401 of the Server at the `web` URL: through Vite, or through the BFF with `--preview`. A cold start takes about 1 to 3 minutes.

   ```bash
   $S/scripts/launch.sh            # or: $S/scripts/launch.sh <RUN_ID>
   ```

   The stack uses ZeroFactor. To test an interaction with a real IdP, give the provider:

   ```bash
   $S/scripts/launch.sh --auth-provider DuendeDemo
   ```

   To drive the production build of the SPA, give `--preview`. See [Production build](#production-build).

2. Read the last lines of the output. They give `RUN_DIR`, the `authProvider`, the `build` (`dev` or `production`), the `web` URL (the app), the `server` URL, and the `dashboard` URL.

The stack is ready when the output ends with `launch: ready.` and the URLs. The run state is in `artifacts/verify/<RUN_ID>/stack.json`. The file `artifacts/verify/.current` holds the RUN_ID of the live stack.

If a resource fails to start or stops, `launch.sh` stops at once and prints the last log lines of that resource. If `launch.sh` fails, run `$S/scripts/cleanup.sh` before you try again. For more log lines, run `dotnet aspire logs <resource> -n 100 --apphost FullstackTemplate.AppHost` (see the `aspire-cli` skill).

If a container fails with `bind source path does not exist` and the folder is on disk, git probably deleted and wrote the folder again, for example in a branch switch. Docker Desktop can keep an old view of the path for some minutes. Make sure that `docker run --rm -v <path>:/x alpine ls /x` lists the files. Then run `cleanup.sh` and `launch.sh` again.

## Doctor

Run the doctor first, and again each time something looks wrong. It is read-only.

```bash
$S/scripts/doctor.sh
```

Each line starts with `ok` or `FAIL`. Exit code 0 means the stack is worth driving. The doctor examines these items:

- The current run and its `stack.json` exist.
- The AppHost pid of this checkout is the pid that `launch.sh` recorded. Thus the stack is ours.
- Each resource is `Running` and `Healthy`.
- The web URL is unchanged, an anonymous `/api/v1/users/me` is 401, `/bff/user` is 204 or 200, and the server `/health` is 200.
- If the stack uses `DuendeDemo`, the Duende demo IdP is reachable. If it is not, no login recipe can pass. A local provider, such as ZeroFactor, is a resource of the stack, so the health check above examines it.
- `HEAD` is the commit of the launch. If it moved, the doctor prints `warn`. Frontend code hot-reloads. For server or BFF code, run `dotnet aspire resource server rebuild --apphost FullstackTemplate.AppHost` (or `bff`).

## Drive

The harness is `scripts/browse.mjs`. It loads Playwright from `frontend/node_modules`, opens Chromium at the `web` URL, runs one recipe, and saves the evidence. It hides the TanStack Router Devtools button of the dev build, because the production build has no devtools. In a narrow window, the button covers the right end of the header, and a tap on the current page fails with `intercepts pointer events`.

```bash
node $S/scripts/browse.mjs $S/recipes/<feature>.mjs [--headed] [--label <name>] [--keep-data]
```

The command prints `ok` or `FAIL` for each step, then `PASSED` or `FAILED` and the evidence path. The exit code is 0 only when the recipe does not throw, the page has no uncaught error or console error, and the recipe has no unhandled promise rejection. A step error that the recipe catches logs `FAIL` but does not fail the run.

An uncaught error in the page (a Playwright `pageerror`) fails the run, even if all steps pass. A browser console error also fails the run, because an error boundary catches a render crash and only logs it. The one exception is `Failed to load resource`: `network.log` records those responses. After the `FAILED` line, the command prints each error on a line that starts with `[pageerror]`. A recipe does not need its own page-error check.

An unhandled promise rejection in the recipe also fails the run. An example is a `page.waitForResponse` that the recipe did not await and that never got its response. `steps.log` records each rejection on a line that starts with `unhandled rejection:`. If a step fails while such a promise waits, the run still writes `result.json` with the error of the step.

To prove a feature in the map, run its recipe. To prove the whole map, run each recipe two times in a row:

```bash
$S/scripts/run-twice.sh                       # each recipe in recipes/ and its folders
$S/scripts/run-twice.sh <recipe.mjs> ...      # only these recipes
```

`run-twice.sh` ends with a table of each run: the status, the rows that the run wrote, and whether the restore put them back. It ends with `run-twice: PASSED` only when each run passed. Run it on each recipe that you add or change.

To prove a new change, write a new recipe in the scratch folder of your run (for example `artifacts/verify/<RUN_ID>/recipes/my-change.mjs`).

Recipe rules. Each rule stops a recipe that passes one time and fails on the next run, on the next day, or on a slow machine:

- Find a row by a search, a filter, or an ID that the recipe made. Do not find it by its place on a page or in a sort order, because other rows can come before it.
- Make the data that the recipe needs. Do not expect seed rows, and do not expect a count of rows that the recipe did not make.
- Take "today" from the time zone of the data, never from the clock of the machine. A recipe that needs a day books its own data for that day. It does not walk from today, because the seed data does not cover each day, and a time after local midnight may not have come yet at the place.
- Wait for a named ready state with `expect(...)`: a heading, a row, a response, or a button that is enabled again. Never wait a fixed time.
- After an action that changes a row, read the row again before the next edit. The response or a reload gives the new `version`.
- In the Add Filter menu, the mouse can close the submenu of a property. This is a product fault, and [#475](https://github.com/pdevito3/FullstackTemplate/issues/475) records it. A user with a mouse gets the same result as a recipe, so do not report it as a limit of the test tool. A straight move across other items of the root list closes the submenu, and the root menu stays open. A wheel over the list moves the hover to another item, and the submenu of that item replaces the open submenu. A pointer that rests on an item for 250 ms opens the submenu of that item, and focus leaves `Search properties`. Until #475 is corrected, obey these rules:
  - To find a property, keep the pointer off the list, and type in `Search properties`.
  - Do not click an item that is out of view. `locator.click` scrolls its target into view, so the items can move under the pointer.
  - To go to a field of the submenu with the mouse, move the pointer level into the submenu. Then move the pointer to the field.
- One fixed clock delays the close of the Add Filter menu. If a recipe sets the clock before the first load and then reloads, the menu takes about 1.7 to 2.2 s to go after a submit. On the real clock, or with no reload, it takes about 0.38 s. If the recipe sets the clock after the first load and then reloads, it takes about 0.45 s. The cause is not known. The menu closed each time in an 8 s wait, so it did not stay open forever. An assertion with a timeout of 1.5 s gives a false result of "stays open". If a recipe checks that the menu closed, use a timeout of 5 s.

A recipe is an ES module with a default export. `browse.mjs` gives it these values:

| Value | What it is |
|---|---|
| `page`, `context` | The Playwright page and its browser context. `page.goto('/')` uses the `web` URL. |
| `expect` | The Playwright `expect` with web-first assertions. |
| `step(name, fn)` | Runs `fn` and logs `ok` or `FAIL` with the name. Put each user action and its assertion in one step. If `fn` fails, the step captures the page as `failure` before the error leaves the step, so a `finally` block of the recipe (for example, a `logout()`) does not change the capture. This capture shows only the viewport, so that an open overlay stays open. A step error that the recipe catches also makes this capture. |
| `capture(name, { fullPage, sweep })` | Waits for `settle()`, then saves a screenshot and an ARIA snapshot. The screenshot is full-page by default. For an open overlay, give `{ fullPage: false }`, because the resize for a full-page screenshot closes a Drawer. In a full-page screenshot of a scrolled page, the fixed sidebar shows at the scroll offset. This is normal. A full-page screenshot also removes a font size that a recipe set with `Page.setFontSizes`: a 24 px font goes back to 16 px, also for the steps after it. So give `{ fullPage: false }` when a recipe sets a font size, or send the font size again after the capture. Give `{ sweep: false }` for a page that a library makes, such as the BackWave dashboard at `/backwave`. See [Sweep](#sweep). |
| `settle()` | Waits two frames, then waits for all finite animations to end. Call it before a click in an animated overlay. Playwright retries a click on a moving element with a scroll, and React Aria closes a popover on scroll. |
| `login(user)` | Logs in through the real BFF and the IdP of the stack. It returns `{ name }`, the `name` claim of the session. Compare the screen with this name. Without `user`, the first user of the IdP signs in: `admin@example.com` (`Admin User`) for ZeroFactor, `bob` (`Bob Smith`) for DuendeDemo. The other users are `user@example.com` and `alice`. |
| `signIn(user)` | Signs in on the login page of the IdP, with the users of `login(user)`. Use it when the login goes back to a page that is not the SPA, such as `/backwave`. |
| `logout()` | Logs out. For DuendeDemo, it follows the return link of Duende. |
| `waitForIdp()` | Waits until the page has left the app for an `http` page, after the app goes to the login. |
| `stack` | The content of `stack.json` (`stack.urls.web`, `stack.urls.server`, and more). |

Minimal recipe:

```js
export default async ({ page, step, capture, expect }) => {
  await step('open About', async () => {
    await page.goto('/')
    await page.getByRole('link', { name: 'About' }).click()
    await expect(page.getByRole('navigation', { name: 'breadcrumb' })).toHaveText('About')
  })
  await capture('about')
}
```

Selector rules:

- Use `getByRole` with the accessible name. Copy the names from the ARIA snapshots (`*.aria.txt`) and from the feature files. Use CSS selectors only where the feature files name them.
- Scope a name that occurs twice. For example, `Add Filter` is a toolbar button and also the submit button of the filter dialog. Use `page.getByRole('dialog', ...)` for the second one.
- The ARIA snapshot joins the text of adjacent elements with spaces. `getByText` does not. If a `getByText` copied from a snapshot finds nothing, match the element with a pattern, or use a `data-slot` handle (`[data-slot="badge"]`, `[data-slot="card"]`).
- Wait for a state with `expect(...)`, not with a fixed sleep.
- To get the API data that the page shows, use `page.waitForResponse` before the action that sends the request.
- To read the ARIA tree of a page that you do not know, call `capture('look')` and read the `.aria.txt` file. Then write the next step.

For interactive exploration, the Playwright MCP server in `.mcp.json` also works. Give it the `web` URL from `stack.json`. Put the final proof in a recipe, because only a recipe gives a repeatable result and saves the evidence in the run directory.

## Data

`browse.mjs` keeps the database of the stack the same across recipe runs:

1. Before the recipe, it copies each table of each database (`appdb`, `bffdb`) to `artifacts/verify/<RUN_ID>/db-snapshot.json`. It skips the job store in the schema `backwave` of `appdb`, because the BackWave workers write it at any time, also during a restore. So the jobs that a recipe makes stay after the run. Find a job by the `tenant` tag of a tenant that the recipe made.
2. After the recipe, also after a failed step or a page error, it deletes and inserts only the rows that differ from the copy. Then it reads the tables again. If one still differs, the run fails with `the restore left these tables different`.
3. If the rows of `appdb` changed, it restarts the `server` resource and waits until it is healthy. This adds about 7 seconds to the run.
4. `result.json` gives the rows that the run wrote in `data.changes`, for example `"appdb.public.tenants": { "added": 1, "changed": 0, "deleted": 0 }`. If the restore or the restart failed, `data.restored` is `false`, and `data.changes` gives the rows that the run wrote. Some of them can still be in the database. If the restore failed before it read the rows, `data.changes` is `null` and `run-twice.sh` prints `unknown`.

Each row that the restore did not touch keeps its `xmin`, which is the `version` of an entity. A row that the restore put back gets a new `xmin`. The next recipe reads its rows from the page, so it gets the new version.

If a run stops before the restore (Ctrl-C, a killed process, a restore that failed), `db-snapshot.json` stays. The next `browse.mjs` run restores it first, restarts the server, and prints `data: an earlier run did not restore the database`. The doctor prints a `warn` line while the file is there. If that restore also fails, for example after a migration changed a table, `browse.mjs` stops. Delete `db-snapshot.json` to keep the rows as they are, or launch a new stack.

The server keeps a cache of the tenant of each user for up to 30 minutes. The restore writes rows behind that cache, because it does not go through the server. The restart clears the cache, so the same user can start a tenant again on the next run. A restart also ends each CSharpRepl connection and removes each patch, so apply a patch again before the next run. `dotnet aspire logs server --apphost FullstackTemplate.AppHost` shows only the new process after a restart. To read what the server logged in a run, use `dotnet aspire otel logs server --apphost FullstackTemplate.AppHost`, which keeps the logs of the earlier process.

Only one recipe runs on a stack at a time. A restore would delete the rows of a second run. Do not drive the stack with the Playwright MCP server while a recipe runs, for the same reason. `browse.mjs` holds `recipe.lock` in the run directory, and a second run stops with `browse: the recipe run with pid <pid> drives this stack`.

To look at the rows after a recipe, give `--keep-data`. The run then takes no copy, restores nothing, and makes no restart, so the rows and a CSharpRepl patch stay. If an earlier run left `db-snapshot.json`, the run still restores it and restarts the server first. A kept user is a member of a tenant, and later copies include that user. So a recipe that starts a tenant for that user fails until you launch a new stack.

## Production build

The dev server compiles each module on request, and React runs in its development mode. Some faults show only in the production build, for example a React Aria collection that keeps old rows, or a missing chunk of a lazy route. To find them, drive the production build:

```bash
$S/scripts/launch.sh --preview
```

`--preview` builds the SPA with `vite build` into `artifacts/verify/<RUN_ID>/spa/`. The BFF serves that build from its web root, as a published BFF serves `wwwroot`, so `web` is the BFF URL. Recipes, `login()`, and `run-twice.sh` work the same way. A frontend change needs a new launch, because the build does not reload. The BFF still runs in the `Development` environment.

Before a release, and after a change to a shared component in `frontend/src/components/ui/`, launch with `--preview` and run `run-twice.sh`.

## Evidence

Each recipe run writes to `artifacts/verify/<RUN_ID>/<label>/`. The label is the recipe file name, or the value of `--label`. If that directory exists, the run writes to `<label>-2/`, then `<label>-3/`, and so on. The output line `evidence:` gives the directory.

| File | Content |
|---|---|
| `steps.log` | Each step with `ok` or `FAIL` and its duration. Each capture with its URL. |
| `NN-<name>.png` | A full-page screenshot. |
| `NN-<name>.aria.txt` | The ARIA snapshot of the page, with the URL on the first line. |
| `console.log` | Browser console errors and warnings, and page errors. Each page error starts with `[pageerror]`. |
| `network.log` | Each response with status 400 or more. |
| `trace.zip` | The Playwright trace. Open it with `pnpm --dir frontend exec playwright show-trace <path>`. |
| `result.json` | `passed` or `failed`, with the error message. `pageErrors` lists the message of each page error and each console error. One entry or more makes the status `failed`. `data` gives the rows that the restore put back. |
| `NN-failure.png` | A capture of the page at the time of the failure. A failed step makes the capture before the cleanup of the recipe runs. A failure outside a step gets its capture after the recipe ends. |
| `sweep.md`, `sweep.json`, `sweep-NN.png` | With `--sweep` only. Each layout and focus fault, the captures and configs where it showed, and a screenshot with a red outline on the element. See [Sweep](#sweep). |

`artifacts/` is in `.gitignore`. The evidence stays after cleanup.

Proof standards:

- Drive the real user path: click the buttons and links that a user clicks. Do not set React state, call internal functions, or use test-only endpoints.
- Capture the action and the result. A recipe needs a capture before and after the change of state, not only the last screen.
- Prove side effects next to the visible result. Examples: the HTTP status and the JSON of the API response, the `__Host-bff` cookie, the `ui-theme` value in `localStorage`.
- Compare the screen with the data. For example, each row of a list must show the values of its API row, not only the right count of rows.
- Read `console.log` and `network.log` after each run. These lines are normal: the 401 lines from the anonymous probes that a recipe makes on purpose, the 404 lines of `GET /api/v1/users/by-identifier/{sub}` for a user with no user record, and, with DuendeDemo, the iframe `sandbox` warning from the Duende pages. Report each other error, even if the recipe passed.
- Run the sweep on each recipe that your change touches. Then look at the screenshots with [ui-review.md](ui-review.md). Report each fault, even if it is not part of your change.
- Read each message on the screen: each alert, toast, field error, and dialog text. Report a message that breaks a rule of [docs/messages.md](../../../docs/messages.md), for example one that shows a code such as `manage_users`, an ID, or a 24-hour time next to a 12-hour field.
- Do not mock the app. ZeroFactor is a mock IdP, but it gives real OIDC tokens. The BFF and the server validate them as they validate the tokens of any other provider. The Duende demo IdP is the only external system.
- At the end of a slice of a spec in `docs/specs/`, run `SpecRuleTests` (see `docs/specs/TEMPLATE.md`, section "Rules"). Each rule of the slice needs a test that names its ID.

## Sweep

The sweep finds the layout and focus faults that a 1280x800 screenshot does not show. Run it on each recipe that your change touches, or on all recipes:

```bash
$S/scripts/sweep.sh                          # each recipe in recipes/ and its folders
$S/scripts/sweep.sh $S/recipes/<recipe>.mjs  # one recipe
```

`sweep.sh` runs each recipe two times: with `--sweep`, and with `--sweep --no-web-font`. The second run blocks the font files, so the page shows the fallback font, as before the web font loads. It prints `sweep: PASSED` or `sweep: FAILED`. A fault fails the run. To run the sweep on one run of a recipe, give `--sweep` to `browse.mjs`.

With `--sweep`, `browse.mjs` does these things:

- It gives long values to the text that the server sends. The fields are in `nameKeys` and `emailKeys` of `sweep.mjs`: `name`, `title`, `summary`, `description`, `label`, `firstName`, `lastName`, `fullName`, `tenantName`, `requestedBy`, `given_name`, `family_name`, `fileName`, and `email`, in an `/api/` answer and in the `/bff/user` claims. Each value becomes a 100-character name with no spaces, or a long email address with a hyphen. Each different value gets a different long value, and a value that came once gets the same long value each time, so that a recipe that compares the screen with the API still passes. An empty value stays empty. The long values are shorter than the maximum lengths of the server, so a form that saves them is valid. Add a key when a new field shows a name or a text that the user writes. This also changes each `/api/` answer that the recipe reads, with `page.waitForResponse` or with a `fetch`. A recipe that compares an API answer with a literal value that it sent, such as the name of a tenant that it made, fails under the sweep. In a recipe for the sweep, find a row by its ID and compare the screen with the API answer, not with the literal. To compare a message of the Server with the values that it holds, read those values with `page.request`, because the sweep does not change the answer of that call. A request with a body over 30 MB, the request limit of the BFF, is not changed: the browser sends it itself, because the BFF closes the connection after its 413, and Node, which sends a changed request, then often gets no answer.
- At each full-page `capture()`, it measures the page at 320, 390, and 1280 px wide, in the light and the dark theme, and with a 24 px default font at 320, 390, and 1280 px. Then it puts back the viewport size of the recipe, the light theme, the scroll position, and the focus. If a resize removed the focused element, the next focus check does not report it.
- At each `capture()` with `{ fullPage: false }`, which holds an open dialog, sheet, drawer, popover, or menu, it measures the page at the window size of the recipe, in the light and the dark theme. A resize or a new font size can close an overlay, such as a submenu, so these captures get no other width and no 24 px font. Give the overlay capture the width that you want to check, for example 1280 px for a dialog, because at 320 px a dialog shows as a bottom sheet.
- At the end of each `step()`, it checks the focus.
- It does not measure a capture with `{ sweep: false }`. Give this option only for a page that the app does not make and cannot change, such as the BackWave dashboard. Report a fault that you see on that page to the project of the library.

The checks:

| Fault | What the sweep finds |
|---|---|
| Page scrolls sideways | The page is wider than the window. The report names the outermost elements, or the text, that go past the right edge. If it finds none, it names the page. |
| Text is cut | Text that is wider or taller than its box, which hides the overflow, with no ellipsis. Text that runs out of a parent that hides the overflow. Text that a box cuts at its left, for example in a `justify-end` flex box. Text in a fixed box that runs past the edge of the window, because a fixed box does not scroll. Text that ends with an ellipsis or a line clamp, with no element that shows the full value. That element is the text or its ancestor. It can get the focus (a tab index of 0 or more, or -1 in a tab list, menu, list box, grid, toolbar, or tree), it is not disabled or `aria-disabled`, and its `title` or its accessible name (`aria-label`, `aria-labelledby`, or its text) holds the full text. The sweep cannot tell whether a press or a focus shows that text. When it passes an ellipsis, press the element and look. An ellipsis counts only where the browser draws it: on the text of a block box, or on the inline children of that box. A flex or a grid box, a `-webkit-box` with no clamp, and a block child of a box with `text-overflow` show no ellipsis, so that text is cut. A clamp shows its ellipsis only on a `-webkit-box`. Text in a scroll container is not cut. Text that is all outside its clip is hidden on purpose, for example the label of a collapsed sidebar item. |
| Text runs past its box | Text that passes the border of a box that holds it, when that box and each box up to it show their overflow. The check goes up from the box of the text to the first box that hides or scrolls its overflow, and it stops at an absolute or a fixed box, and at a table. The heading check reports text that passes its own heading, and this check reports a heading that grows past its parent. A long word then runs over the next element, for example the close button of a toast, or past the edge of a list that scrolls only because of that word. A flex item grows with the word, so the text can stay in its own box and pass its parent. The report gives the overrun in px and the box. Text that runs more than half its font size below its own box is also reported, because the box has a fixed height and the next lines print over the next row. Text that does not wrap (`nowrap` or `pre`) is not reported when it passes a box that fills a box that scrolls, because the user can scroll to it and this is how a line of code or a row of tabs works. Text with no letter or digit, such as a `|` between words, is not reported, because it loses nothing. |
| Heading text runs past its box | A heading (`h1` to `h6`, or `role=heading`) whose text is wider than its content box. A heading shows its overflow, so a long word can run past the heading and over the gutter, but stay inside the window. The report gives the overrun in px. Text that a box in the heading clips, such as a title that ends with an ellipsis, counts only up to the edges of that box. A heading that hides or scrolls its own overflow, and an inline heading, are not checked. |
| Overlay goes past the window | A dialog, alert dialog, menu, list box, tooltip, or popover that goes past the left or the right edge of the window. |
| List grows past its max height | An element whose inline `max-height` lets it grow taller than the `max-height` in pixels of its class. React Aria sets an inline `max-height` on a popover from the space on the page, and an inline style wins over a class. Give the React Aria `Popover` a `maxHeight` instead. |
| Fixed-height bar wraps | A `header` or a `[role=toolbar]` whose height does not come from its content, with its text on more than one line, or with text that runs out of its height. A bar whose height comes from its content can wrap. |
| Focus goes to the body | The focus is on the body, the element that had it last was removed, disabled, hidden, or made inert, and the focus is still on the body 1 s later. A navigation can hold the focus on the body for some time, because the root layout moves the focus only when the navigation ends. A step that finds a loss takes 1 s longer, even if an element gets the focus before the end of that 1 s. A step with no loss does not wait. |

The sweep checks the focus only at the end of each step. Make a step for each action that can move the focus.

`scripts/sweep.test.mjs` tests the layout and focus checks on small pages, with no stack: each form of cut-off text that must fail, each planned truncation that must pass, a focus that stays on the body, a focus that moves late inside and outside the limit, and a focus that returns to the body. When you change a check, add its forms to the test. Run the test with `node --test $S/scripts/sweep.test.mjs`. CI runs it.

### Known limits

The sweep reads computed styles, and these do not show intent. So it does not find each fault, and it can report text that is correct. Read the screenshots also.

The sweep does not report these faults:

- Text that does not wrap and fills a box that scrolls: a badge directly in a dialog body, an option in an `overflow-y-auto` list, or a stretched button in a dialog footer. `overflow-y: auto` computes `overflow-x` to `auto`, so this looks the same as a line of code. The user can scroll to the text.
- Text that wraps, directly in a box that scrolls, or in a flex item directly in that box. The check stops at the box that scrolls.
- A word that fits the border of its box but enters padding for an absolute child, such as the check icon in `select.tsx`.
- `flow-root` or `inline-block` with a clamp and a fixed height, in a link or a button, which cuts with no ellipsis. Chromium computes these the same as a real clamp.
- A fixed box whose rows are separate elements, when no row crosses the edge of the window.
- Text in a box with no fixed height, under a parent with a fixed height and visible overflow. The check of the height examines only the box of the text.
- Text that runs half its font size or less below its box. A tight line height looks the same.
- Text directly in a box that cuts it at its top, for example with `justify-end` in a column.
- Text directly in a column with a fixed height and `justify-end`, with no clip, which grows up past the top of the box.
- An auto table that runs past its parent and stays in the window. The check stops at a table.
- Text with only symbols, such as `$$$` or an emoji, that runs past its box. If a box cuts this text, the sweep reports it.
- A focus that stays on the body until less than 1 s after the end of the step, and then moves to an element that still has it at the end of that 1 s. The element can be the wrong one.
- A focus that moves to an element in that 1 s and then leaves that element with a blur after the 1 s.
- A loss after the end of the step. The next step reports it. If the step is the last step of the recipe, the sweep gives no report.

The sweep can report these forms, which are correct:

- A flex row of fixed cards under a wrapper in a box that scrolls sideways. It looks the same as a row in a dialog body whose name grows over its button.
- A line of code in a left-aligned `max-width` box in a box that scrolls.
- A line of code beside a gutter of line numbers in a box that scrolls.
- A child with a negative margin, when its parent has no padding to match.
- A fixed element in a transformed parent, an absolute child between two text nodes, and `text-indent: -9999px`.
- A closed box of height 0 with its text directly in it, a fade mask, and a line clamp with a separate `Show more` button.
- A truncated box with its own text and a link, such as `By <a>name</a>`. The sweep looks for a focusable element from the box of the text, not from its child.
- Text that is placed below its box on purpose: `line-height: 0`, `height: 0` with a visible label, an inline `position: relative` with a `top`, and a large `vertical-align` in a box with a fixed height.

## Cleanup

Stop the stack before you finish, also after a failed attempt:

```bash
$S/scripts/cleanup.sh
```

The script stops only the AppHost whose pid `launch.sh` recorded, and deletes `artifacts/verify/.current`. It never stops a stack that it did not start. It does not delete `artifacts/verify/<RUN_ID>/`.

Then the script finds each process whose cwd is in this checkout, with `scripts/leftover-processes.sh`. A leftover can hold ports that the stacks of other worktrees need. While one runs, the script exits with a non-zero code and prints the pid, the folder, and the command of each one. To continue:

1. Stop each process in the list that you started, by its pid.
2. If you did not start a process in the list, do not stop it. Tell the user.
3. Run `cleanup.sh` again. A second run with no stack does only this check.

These processes do not count: the shell that runs the script and its parents, the processes of other worktrees, and the processes of a session (a terminal shell with no script, an agent CLI, its MCP servers from `.mcp.json`, and its `caffeinate`). A command in the same pipe as `cleanup.sh` counts, so run `cleanup.sh` with no pipe. The commands of other agents in this checkout also count. Thus run this skill in a git worktree when other agents work in the main checkout.

Cleanup is complete when the script exits with code 0 and prints `cleanup: no process is left in this checkout.`, and `dotnet aspire ps` does not show this checkout. If you change `leftover-processes.sh`, run `scripts/leftover-processes.test.sh`.

Do not kill processes by name (`dotnet`, `node`, `vite`). Other worktrees and the user run the same processes.

## Feature map

The feature map is in `features/`. Read `features/README.md` first. Each feature file gives the user entry points, the recipe, and the observable proof. When a change touches a mapped feature, prove each entry point that the file lists. When you add a user-facing feature, add a feature file and a recipe for it.
