# Decision Log

Each entry: the decision, why, and what would make us revisit it.
Status: **Decided**, **Leaning** (direction agreed, details pending), **Open**.

---

## D1 — Users and budget model · Decided (2026-12-11)

One household, up to 3 members, one shared budget. All income is pooled, budget percentages are
applied to total income, all expenses come out of the pool. Every movement records its author.

## D2 — Language: C# / .NET · Decided (2026-12-11)

Stay on C#. Alternatives considered:

- **Kotlin Multiplatform** — strongest Android story, but web target less mature and a full language switch.
- **Rust (Tauri, Dioxus, Leptos)** — speed is irrelevant for this workload (I/O bound), steep learning curve.
- **Flutter / TypeScript + Capacitor** — viable, but no advantage over C# for this project.

Revisit if MAUI's Android tooling becomes a blocker.

## D3 — Database: PostgreSQL (replacing Azure Cosmos DB) · Decided (2026-12-11)

The data is relational (tree, budgets per category per month, movements, accounts, investment cash
flows). Postgres gives SQL for reporting, exact `numeric` money, foreign keys, and portability
(`pg_dump` / `pg_restore` to any host). Cosmos was a learning experiment.

## D4 — Architecture: clients → API → database · Decided (2026-12-11)

Clients never talk to the database and hold no secrets. An ASP.NET Core API owns business rules,
authentication and persistence. Fixes the prototype's embedded Cosmos key.

## D5 — Clients · Decided (2026-12-11)

- **Android:** .NET MAUI Blazor Hybrid app, needed for the notification listener.
- **Web + Windows:** Blazor WebAssembly **PWA** (installable from Edge/Chrome; one deployment
  updates every device).
- **Shared UI** lives in a Razor Class Library used by both heads.

PWA trade-offs accepted: web push notifications work on Windows through the browser; no deep OS
integration (tray icon, reading other apps), which a budget app doesn't need.

## D6 — Offline: outbox, not full sync · Decided (2026-12-11)

Clients cache read-only data (category tree, current month) and queue new movements locally
(a file on Android, IndexedDB in the PWA; first planned as SQLite on Android, see part 1 below). The queue flushes
when online. Each entry carries a client-generated ID so retries are idempotent.

- **Implemented (#110, part 1): the outbox, in the screens.** Only new movements are queued (income, edits and deletes
  still need the server), in both apps (each with its store: part 2, below).
  - **The store** keeps the queue as one text (a file on Android, one IndexedDB entry in the PWA; not SQLite), and
    changes it in one step under a lock every tab shares (the latest read, changed, written), so tabs don't write over
    each other; one tab sends at a time. Its format is the app's own, pinned by a test. A store that fails keeps
    nothing; a queue this app can't read shows as empty and is never written over.
  - **When:** a new movement that gets no answer at all, while still signed in as the same member, is kept on the
    device and the form closes saying so. A server error isn't kept: the server answered, so the form offers to try
    again as before.
  - **Sending** (`OutboxSender`, the one place that says what an answer means): once signed in (each time), when a
    movement is queued, when the app returns to the front, and after a failure on a growing wait (30 s, 1, 2, 4, 8,
    then every 15 minutes), and 3 seconds after the connection comes back (a network is often reported a moment
    before it carries requests; part 2, below); the oldest first, one at a time.
    Saved, or saved before as it is: taken out. No answer, or the sign-in not working: kept, and sending stops until
    the next try; so is the server out of reach behind its proxy (502, 503, 504: an outage parks nothing). Another
    server error, or a 403, 404, 408 or 429 (not what the API answers a new movement): kept and counted; after five
    in a row it waits as «El servidor no lo aceptó», so the rest is sent. A send that finds another under way
    (another tab's) tries again shortly; each send reads the queue again first (and sends nothing when it can't), so one discarded meanwhile isn't
    sent. A correction follows the same rules (refused again, it waits again, saying why). A 409 at its id (saved
    before with other values): it waits saying so («ya se había guardado, sin tus últimos cambios»), to be discarded.
    Refused: it waits with why, to be corrected (sent again with its id) or discarded. Logged by someone else on this
    device: not sent, and only discarded. Why one waits is kept as a reason, worded when shown. Merchant and note are
    kept as the server keeps them (trimmed, none when empty), so the one saved is recognised.
  - **On screen** (Movimientos): a kept movement shows on its day, at the top, tagged «Sin enviar», and isn't counted
    in the totals until it is sent (the month then reloads, D29). One the month already has as it is (its answer was
    lost) shows once, and goes from the queue. «Descartar» waits while that movement is being sent; «Deshacer» puts it
    back as it was.
  - **Signing out** with movements waiting says how many will be lost (or that it couldn't check), and clears them; a device the server refuses
    (revoked, idle, replaced; in a browser, also one whose cookie was cleared, since every 401 there is the server's)
    loses them too, and says how many («Se descartaron N movimientos sin enviar de este dispositivo»), or that it
    couldn't. An app that only can't read its token keeps them (D15: pairing again picks them up for the same member).
    «Deshacer» after a discard puts nothing back once the device signed out.
- **Implemented (#110, part 2): the stores, and the connection coming back.** The queue is kept in the browser's
  IndexedDB unless the app says otherwise (`AddAppOutbox<TStore>()`, as the Android app does).
  - **The web app** (`IndexedDbOutboxStore`, with `outbox.js`): one IndexedDB entry for the site, which every tab
    shares. A change takes a Web Lock every tab shares, reads the entry, has .NET change it, and writes it back
    (a strict-durability transaction, done before the lock goes), so a tab never writes over another's movement.
    Another lock, not waited for, lets one tab send at a time. A change that can't start within 10 seconds (a tab
    stuck holding the lock, a database that doesn't open) fails, as any failure of the script or the browser's
    storage does: nothing is kept, and the form still sends. So a stuck tab (rare: one frozen mid-change) delays
    things rather than blocking them: about 10 seconds for each change (Movimientos waits that long for the queue
    before showing the month, and the form up to about 20), accepted (the user's choice). The first write asks
    the browser to keep the site's storage (`navigator.storage.persist()`: Chrome decides without asking, an installed
    app gets it; Firefox may ask), so a short disk doesn't evict it. Safari, used in a tab rather than installed,
    still deletes a site's storage after 7 days of use without a visit, while the device stays paired: kept movements
    are lost then, without the notice above. The family uses the Android app or an installed PWA; install it on an
    iPhone.
  - **The Android app** (`FileOutboxStore`, `Mobile/Outbox`): one file in the app's private folder, which backups and
    device transfers leave out (as the token's, D32), written durably (`Mobile/Storage/DurableTextFile`, shared with
    what the phone captured, D7, over `DurableFile`, shared with the token's store: written, flushed, renamed over the
    old one, the folder flushed), the whole change off the screen's thread. One process, so one change at a time is
    enough.
  - **The connection coming back** (`AppConnection`, with `connection.js`, as `AppFocus` for the app's return, D29):
    the page's `online` event, in both apps (the Android app's WebView follows the phone's network; the phone checks
    it, `docs/development.md`). A signal for the whole app: the sender listens, and so can what comes later (#111's
    notifications, the cached data). 3 seconds later the queue is sent and the waits start over; a send it finds
    under way (its request perhaps lost with the old network) that then gets no answer is tried again as shortly.
  - The queue isn't encrypted on either: it holds what the screens show anyway (amounts, rubros, merchants, notes),
    in the app's or the browser's private storage (not encrypted at rest there, nor out of reach of the browser's
    extensions on the site), and it leaves the device with signing out or a refused device.
- **Implemented (#110, part 3a): opening with no connection.** A device that can't reach the server when it starts
  (or the server fails) opens as the member who signed in last on it, the user's choice: every screen works as when
  the signal drops with the app open (one offline mode). Screens that need the server say they couldn't load; what
  can be done offline (logging a movement, part 3b) is kept.
  - **What the device remembers** (`IDeviceMemory`: small texts by name, in the browser's localStorage under the
    app's prefix or the Android app's own preferences file, out of backups; never needed, so a failure is nothing
    remembered): who signed in, after each sign-in that reached the server, in a shape pinned by a test; one that
    isn't a whole member this app wrote counts as nobody. All of it is forgotten whenever the device is signed out,
    and as soon as signing out starts, with nothing remembered while it is under way, and once more if it ends
    without certainty (an answer lost on the way leaves nobody to open as, whatever another tab did meanwhile; the
    user's choice).
  - **Confirming it:** `DeviceSession.Unconfirmed` says the server hasn't confirmed the member yet. The next sign-in
    or access token that reaches the server does (who the server says, a role changed meanwhile included), or signs
    the device out (refused: it loses what it kept, as above). It is tried 3 seconds after the connection comes back
    (as the outbox's sending), at once when the app returns to the front, and when another tab signs in; «Sin
    conexión» (now only for a device that remembers nobody) does the same by itself. A try that fails changes nothing.
  - How long a device that can't reach the server keeps opening as its member isn't limited (the user's choice).
  - The API decides what anyone may do; a remembered role only shapes the screens, as a signed-in one does (D15).
- **Implemented (#110, part 3b): the movement form offline.** Each time Movimientos loads the category tree, the device
  keeps it (`KeptTree`, in what the device remembers: only what the form needs, the categories' opening balances left
  out; read back strictly, a tree that isn't whole or has an id twice being none, `KeptText`). Everything the device
  remembers is kept through the session (`DeviceSession.RememberAsync`): never while signing out or signed out, so a
  load that answers after a sign-out began leaves nothing behind. When the month can't load and nothing real is on
  screen (or the month asked for isn't the one shown), the screen shows «No se pudieron cargar los movimientos.» with «Reintentar», the movements kept on the device
  for that month below it, with the category chips and the search (a filter from the address shows, and can be cleared;
  the user's choice), but no total; «Nuevo movimiento» (and the phone's +) works from the tree just loaded or the one
  kept, the user's choice; «Recientes» is empty, as it comes with the month. With no tree at all the screen offers to
  retry as before. A month already on screen stays when a reload fails (it says so); sent movements leave what was kept
  only once a month that shows them has loaded. When the connection comes back, a Movimientos that couldn't load (with
  the tree or without) loads by itself (the user's choice).
  - A new movement starts on today whenever the screen follows the date, even while it still shows the old month (a
    screen that couldn't catch up past midnight on the 1st, offline); on the 1st of a month only when one was picked.
    Moving to another month that can't load (after saving there, the arrows, catching up) shows it without its data,
    with what was kept for it; only a reload of the month on screen keeps that month. Offline, a filter or search that
    hides every kept movement says «Ningún movimiento coincide.», as online.
  - A rare overlap of two sign-outs may leave the member remembered (the user's choice).
  - D17's accepted edge stays accepted (the user's choice): a movement saved whose answer was lost, deleted meanwhile
    by someone, comes back when the device sends it again.

## D7 — Automatic capture from bank notifications · Leaning (2026-12-11; step 1 decided 2026-12-27)

- Android `NotificationListenerService` reads bank-app and SMS notifications (user grants access once).
- The family uses several Colombian banks; one is the first parser target (list kept in `docs/private/`).
- **Step 1: record raw notifications** from bank apps to build parsers from real samples (#111, decided with the
  user before any code, as these are the most sensitive data the app holds):
  - **Only on the phone**, in Teddy's private storage (no backup carries it, D32); nothing raw goes to the server
    (the parsed captures will, #113).
  - **Kept 30 days**, then deleted by themselves, whenever anything reads or writes them (not only when a new one
    comes, so turning access off doesn't keep them).
  - **Only the apps the user switches on**: Teddy lists the apps that posted a notification since it was given access
    (their names and packages only, kept 30 days after their last notification unless switched on), and those already
    showing one when Android connects it (#151: the banks can be switched on right away; what those say is neither read
    nor kept, a switched-on app's too; after signing in again they wait for that, or for each to post), and records the switched-on ones, per phone. The Android app only. The screen
    says that an app switched on keeps all of its notifications (an SMS app: every message); the rows keep their place
    while it is open, so a tap never lands on a row that moved. Ongoing notifications and group summaries aren't noted,
    and a notification Android reports again unchanged (its key, title and text) is kept once. That can also merge two
    equal purchases in a row if a bank reuses one key: fine for samples, but the review inbox (#113) must tell a real
    repeat from an update (by Android's notification time, say).
  - **Nothing outlives the sign-in**: whenever the device ends up signed out, for any reason (signed out, revoked, a
    token it couldn't read), it forgets what was captured and the switches, and nothing is recorded until it signs in
    again (also on a fresh install). A forget that couldn't be saved says so and is tried again at every signed-out
    start. A device revoked from another one stops recording the next time Teddy opens (or checks its sign-in).
  - **Reconnected by itself**: a stopped app (force-stopped, or killed from Recents, as Xiaomi does) has its
    listener disconnected until something reconnects it; asking Android for a rebind isn't enough there, so a few
    seconds after Teddy starts with access given and still no connection, it turns its listener off and on, which
    Android takes for a change of the app and reconnects. Tried on the phone.
  - **Kept in a versioned format**: a later app reads it; one it can't read shows as nothing and is never written
    over (as the outbox, D6), so an update can't lose the samples, unless it wasn't written for 30 days: then all it
    held has aged too, and it goes. When the phone can't write (full), the screen still shows what hasn't aged.
  - **Samples for the parsers** are collected in Teddy (a release), not in «Teddy dev», which can be read over USB
    (D32): there only made-up test notifications. They leave the phone masked (digits replaced: amounts, card and
    account numbers, dates; the words kept), to a file the user copies to `docs/private/` on the PC: never in the
    repo, an issue or a chat in the clear, nor read from the phone by any other way.
  - **Implemented (#111, part 2): the masked export.** A switched-on app with some kept has its own «Exportar» in
    «Notificaciones»: one app at a time, so only a bank's notifications leave (not, say, an SMS app's messages). It
    writes them to the phone's Downloads folder (through the media store: no permission, no other app or service), as
    `teddy-muestras-<package>-<date>-<time>.jsonl`, one file per app (the Gregorian calendar whatever the phone's
    language; the snackbar gives the name the phone gave it): one notification a line as JSON (the app's name and package, the title and the text,
    oldest first, without when). Masked (`CaptureSamples`): the text read plain (fullwidth forms as plain ones,
    invisible characters gone), every number character as «#» (any kind: dots, commas and signs kept, so a parser
    sees the format: «$#.###.###,##», «**####») and the signed-in member's Teddy name, word by word, as «[nombre]» (any
    case or accent; words of three letters or more). Every other word stays as it comes, other people's names
    included (the screen says so); accepted: a name of only short words hides nothing, and a three-letter particle
    in it («Del») is hidden everywhere. The file holds the text in that plain form, so a bank's parser (#112) reads
    notifications through the same step. Only masked samples can be saved (`MaskedSamples`, whose only maker is its
    own `Of`). Teddy replaces an app's earlier export with its new one, deletes its exports more than 30 days old when
    it opens signed in and once a day as notifications come (it can run for weeks without starting again), and all of
    them on a sign-out (an export that finishes after one goes too) (after what it captured, with the same warning when they couldn't
    be: tried again at every signed-out start), trashed or half-written ones too; the screen asks to delete the file
    once copied (an uninstall leaves it). The file is copied to `docs/private/` by hand or pulled
    over USB (`adb pull` of that file only, agreed with the user 2026-12-27; the capture store itself is never read).
    Code under a `Capture/` folder is security-relevant (CLAUDE.md).
- Extraction: one template parser per bank (amount, merchant, account/card).
- Categorization pipeline: merchant → rubro memory → (later) fast classifier → (later) LLM fallback.
- Captured movements land in a **review inbox**; known merchants can auto-confirm once trusted.
- Must detect **transfers between own accounts** and **credit-card payments** so they are not counted as expenses.
- APK distributed directly to family devices (sideload); no Play Store.

## D8 — AI / categorization · Leaning (2026-12-11)

Start with rules + merchant memory. Later, a fast fixed-output text classifier (e.g. ML.NET
multiclass text classification) trained on confirmed captures. Optional self-hosted LLM (Ollama)
on the server for cold-start merchants, keeping data off third-party services.

## D9 — Deployment: Docker Compose, host-agnostic · Decided (2026-12-11)

Everything runs as containers (reverse proxy, API, Postgres, later Ollama; backups run on the host, D27) so the stack
can move between a cloud VM and a home server without changes.

## D10 — Prototype code is not migrated · Decided (2026-12-11)

The current ~1.5k-line prototype (static in-memory dictionaries, events, direct DB writes from the
client) doesn't fit a server-backed design. Rebuild; reuse ideas and some Razor UI.

## D11 — Treat it as a real project: GitHub Flow, tests, CI/CD · Leaning (2026-12-11)

- **Branching:** GitHub Flow. `main` is always deployable; work happens on short-lived branches merged
  through pull requests, merged with a merge commit titled after the PR (Conventional Commit titles).
- **Ruleset on `main`:** PR required, CI checks must pass, no force-push or deletion, merge commits only.
- **Tests:** xUnit for domain logic and bank parsers (fixtures are anonymized copies of real
  notifications: same format, made-up amounts and merchants, per D12), integration tests against real
  Postgres via Testcontainers, bUnit for the screens, Playwright for what only a browser runs (D31).
- **CI (every PR):** build, format check, tests, Docker image build.
- **CD:** merge to `main` → image pushed to GitHub Container Registry → deployed to the VM.
  Tag `vX.Y.Z` → signed APK attached to a GitHub Release (implemented: D33).
- **Hygiene:** Dependabot, secret scanning with push protection, CodeQL.
- **Fresh start:** tag the current code as `v0-prototype`, then replace it with the new solution layout.

---

## D12 — Public repository, no personal data · Decided (2026-12-11)

The repo stays public: rulesets, Actions, CodeQL and secret scanning are free, and it doubles as a
portfolio project. Real figures, names and account details never go in: spreadsheets, `.csv`
files and `docs/private/` are gitignored. Bank parsers will name banks in code, which is acceptable.
Test fixtures use made-up amounts and merchants.

## D13 — Updates reach the family automatically · Leaning (2026-12-11)

- **PWA:** updates itself. When a new version is ready, the app shows "Hay una versión nueva · Actualizar";
  tapping it switches and reloads (D28).
- **Android (sideloaded APK):** the app checks GitHub Releases for a newer version, downloads the
  APK and opens Android's installer. Android requires one tap to confirm for apps not installed
  from a store. A zero-code alternative is the open-source Obtainium app, which watches GitHub
  Releases.
- Depends on the release workflow (signed APK per version tag) from D11. Implemented for Android in D33 (Teddy
  downloads it and opens the installer; Obtainium not needed).

## D14 — Budget model follows the spreadsheet · Decided (2026-12-11)

- **Budget level:** one percentage per top-level category per month, applied to that month's
  total income. Finer-grained limits may be discussed later.
- **Income:** recorded as individual entries (member, source, date, amount). An entry counts toward
  the month it is received in.
- **Savings:** a contribution is a movement in a savings category (`kind = savings`, D17). Later it also serves as an
  investment cash flow. The investments module (accounts, valuations, XIRR) is out of scope until phase 4.
- **Carry-over:** per top-level category, continuous across months and years (no yearly reset);
  overspending carries forward as a negative.
- **The budget starts at the first month with saved shares (#26).** Each category starts that month with its opening
  balance (what it had just before) and carries month by month from there; earlier months carry nothing (their income
  and movements still show on their own screens), so spending before any plan never counts as overspending. Saving
  or importing (#27) an earlier month's budget moves the start back; nothing else is stored for it. Accepted: that
  can't be undone on screen (a month's own shares can't be removed), so Presupuesto asks before saving a month
  earlier than the start (#26, part 2), saying the opening balances and the spending from then on will count.
- **Implemented (#26, part 1): the monthly view API.** Everyone signed in reads `GET /api/overview/2026-12`: the
  month's income, when the budget starts, and per top-level category its share in force, target (income × share, to
  the cent: `CarryOver` now rounds with `AllocationShares.Target`, so what is carried is what the screens show), what
  it brought from the month before, what was available, spent (net of refunds) and is left, plus where it was spent
  that month (its concepts and rubros with movements, in the family's order, each saying whether it is archived:
  #155). A category with no share has a target of 0 and spends from its balance. Active categories come first in the family's order, then archived ones that
  still have a balance or had movements in the month. An active category is listed from the first month it holds
  anything on: from the start when it has an opening balance (by definition, what it had then), else from its first
  month with a share or movements; a new, empty one appears once it gets one, and none vanishes and comes back. No
  dates are read for it (`created_at` is only an audit field), so imports (#27) need nothing special. Hiding a
  category doesn't change what it carries. Spending counts by the
  rubro's current place in the tree, so moving a concept or rubro to another category moves what it spent since the
  start, and so the carried balance, with it (data-model.md, decision 2). The rules are in Domain (`BudgetMonths`:
  the start, the shares in force each month, which categories a month lists; `CarryOver`), so mutation testing
  covers them. Everything is calculated on each read, in one snapshot, from one query per kind of row
  (`MonthOverview`). The month comes from the address, so the server needs no time zone.
- **Implemented (#26, part 2): Inicio, the monthly view.** The home page keeps its greeting and shows one month at a
  time ("‹ ›" as in Ingresos): the month's income, then one card per category with what is left (red when
  overspent), its target and what it brought from the month before, what was spent of what was available, and a bar
  (full once all was spent, and whenever the category is overspent). The percentage rounds toward what is left
  (below 100 % down, above it up), so it never reads 100 % with money left or overspent; it is left out when nothing
  was available or refunds outweigh what was spent. Tapping a card opens where it was spent: its concepts with
  their totals, and their rubros. Archived categories come after, under "Archivadas". A month before the budget
  starts says when it starts; one in it with nothing listed says so; without a budget, admins are pointed to
  Presupuesto and members told who creates it. In Presupuesto, the month's answer now carries when the budget
  starts (`BudgetStartsOn`, from the same read), so a month before it says so, and saving a month earlier than the
  start asks first (the dialog checks it).
- **Amended 2026-12-21 (#91, PR 4): Inicio redesigned.** The overview carries each category's colour and kind
  (a savings flag until 2026-12-22, D17). Each card has a status (Domain's `CategoryStatuses`, so mutation testing covers it):
  - **Excedido:** a "Del mes" or fund category with what is left below 0 (by half a peso or more since 2026-12-22,
    below; also one that came in overspent and spent
    nothing yet).
  - **Casi al límite:** a "Del mes" category from 85 % of what was available spent. A fund is judged like "Del mes"
    but is never "Casi al límite", and its figure reads "En el fondo" (since the kinds of 2026-12-22, D17).
  - **En curso:** spending below that.
  - **Sin gastos:** nothing spent net.
  - **Meta cumplida:** a savings category that put away at least its target. A savings category is never over nor
    near a limit (its spending is money put away), so it is otherwise En curso or Sin gastos, and never counts as
    overspent.

  Overspending reads "Excedido por" with a positive amount. A savings card measures what it put away against its
  target: its figure is always "Ahorrado" (also $0, and whatever its balance, so never a negative "Te quedan"), and
  its bar and percentage are of its target (full at "Meta cumplida", above 100 % when it put away more); its panel
  reads Meta, Ahorrado and "Te falta" (what is still missing, $0 once met). Any other card's (Del mes or fund) bar and
  percentage are of what was available. The month's totals are sums over the categories listed,
  calculated on the screen (by kind since 2026-12-22, below).
  - **Wide screens:** the summary cards (by kind since 2026-12-22, below), and the cards beside a panel with where the
    selected one went (the first until another is picked).
  - **Phones:** one summary card (for «Del mes» only since 2026-12-22), a banner naming the overspent, and the cards
    as an accordion, one open at a time.
  - **Where a category went:** its concepts and rubros from most to least spent, each concept with its share of what
    was spent (the concepts with spending: a refund concept lists its amount with no share), so the shares add up to
    100 % before rounding and match the bar split by concept. An archived concept or rubro carries the «Archivado»
    tag, as in Categorías, Presupuesto and «Resumen» (#155), so look-alike names can be told apart.
  - **What was brought:** in the month the budget starts it is the opening balances, so the card reads "Saldo
    inicial"; after it, "Traías $X de {mes anterior}".

  The «Ver movimientos de {categoría}» link comes with Movimientos' category filter (#91, PR 5).
- **Amended 2026-12-22 (#91): Inicio's summary by kind, whole pesos, a wider Inicio.**
  - **The summary** sums by kind (D17), so funds you may not spend this month don't swell "what is left":
    - «Disponible del mes»: every category's available, with the income and what was brought under it, and «Los
      porcentajes suman N %, no 100 %.» (as Presupuesto says it, `AllocationShares.AddUpToWhole`) when they don't.
    - «Gastos del mes · te quedan»: what is left of the «Del mes» categories, with what they spent of what they had,
      and how many categories of any kind are overspent (an overspent fund counts too).
    - «En fondos»: what the funds have; «Ahorrado»: what was put away of the savings targets. Each shows only when
      the month lists such a category.
    - Phones: one card, «Te quedan para gastos del mes», for «Del mes» only.
    - The sums by kind are calculated on the screen (`MonthTotals`, `KindTotals`) from the figures the server sends.
  - **Whole pesos:** every amount on screen is rounded to the peso, half away from zero (`Formats.Money`); what is
    stored keeps its centavos. A form's «Se guardará» preview, and the texts that name one entry (a delete's question,
    a row's «Acciones» label), show the exact amount. Overspent starts at half a peso over (`CategoryStatuses.OverBy`,
    `Overspent`, `IsShort`), exactly where what is left shows as at least «-$ 1»; less shows «$ 0» and isn't red. A
    difference under half a peso either way counts as none (`ShowsAsNone`): a card whose remaining shows «$ 0» reads
    exactly «100 %», a «Del mes» or fund card not overspent never more, and a savings goal within half a peso of its
    target is met. Rounded parts can differ from their rounded total by a peso.
  - **Layout:** the month switcher sits in the header on wide screens (its own row on phones; away from this month,
    «Este mes» at its end goes straight back, as that many taps of the arrows would, and the screen follows the date
    again: #160; «Resumen»'s year switcher has «Este año», the same pill, `PeriodSwitcher`. The button is a calendar
    icon (the user's choice, #222), its name for screen readers and, while it works, on hover. It works by the month
    or year on screen and stays on now, disabled, so the arrows never move between taps; on its tap the focus goes to
    the heading, before the period loads (never late); while the month asked for loads, the arrows move from it), and
    Inicio is up to 1440px wide (the other screens stay at 960px until their redesign). Each segment of «¿En qué se fue?» names its
    concept, amount and share on hover. The logo's dot shows only when a new version waits, with the «Actualizar»
    bar.
- **Implemented (#22, part 1): the income API.** Everyone signed in reads a month's income (`GET
  /api/income?month=2026-12`: its entries in the order received, and their total, calculated) and records, edits
  and deletes any entry: the budget is pooled, and who recorded each entry is kept (`created_by`).
  - A new entry carries its id, a UUID v7 the app makes when the form opens (data-model.md, principle 2): sending
    it again after a lost answer saves nothing new (200 with the entry saved before); the id with other values is
    refused at the id (409), so the screen can tell the entry is already saved. A retry finds the saved entry before
    any rule a new one must meet, so it is answered with it even if its earner was deactivated since (#24, shared
    with movements: `AppMadeIds`). Accepted edge, rare with three people: a retry after someone deleted the entry
    saves it again. Revisit it with the offline outbox (D6), whose replays make it likelier.
  - An entry names an active member as its earner, or none for the household's income, and may keep naming a
    member deactivated since. Its amount is more than 0 (`IncomeAmounts`, in Domain so the form checks it too), its
    date from 2000 to a year from today (`Dates`: a typo like 2062 would file it where nobody looks), its
    description an optional note (`Notes`).
  - Deleting is for good: nothing points at an entry. It was confirmed first; since #91 (PR 6b) it asks nothing and is
    sent once «Deshacer» has gone, as in Movimientos. Additions (#24), edits and
    deletes are logged (`IncomeAudit`: member, device, entry; no amounts; a retry that saved nothing isn't).
  - `GET /api/members/names` gives every screen the members' names (no roles or devices), for "who earned it" and,
    later, "who logged it". `?month=` is "yyyy-MM" (`Months`, in Contracts); responses and code carry the month's
    first day.
- **Implemented (#22, part 2): Ingresos, the income screen.** Everyone sees one month at a time ("‹ ›" move
  between months, from 2000 to a year ahead): its entries in the order received (day, kind and who received it, or
  "Hogar"; the note; the amount) and the month's total. "+ Ingreso" opens a dialog that starts as the person signed
  in, a salary, received today (or on the 1st of the month shown), with the amount empty; the amount shows as it
  will be saved and can't be saved when it breaks `IncomeAmounts`, nor the date outside `Dates` (typed as
  d/m/yyyy, or picked from the calendar). Each row's menu edits (the dialog says who recorded it; an earner
  deactivated since stays choosable for their own entries) or deletes, confirmed first. Once saved, the screen
  shows the month the entry was saved in.
  - The entry's id is made when the dialog opens and kept while it stays open, so "Agregar" again after no
    answer saves it once. A 409 at the id (it had been saved, then the form was changed) closes the dialog and
    says the entry is already saved, to edit from the list. Whenever the dialog closes after a save that got no
    answer (that 409, Cancelar, a tap outside), the screen shows the month of the first such save: the entry keeps
    the values of the first save that reached the server, so that is where it may be. A
    delete answered 404 counts as done (a retry after no answer, or someone else deleted it).
  - While a dialog saves, a tap outside it or Escape doesn't close it (`SendingDialog`, both dialogs): closing
    then reloaded the list before the entry landed, and adding it again saved it twice. A refusal shown at a field
    goes once that field changes; after an earner was deactivated meanwhile, the dialog's choices are read again
    (whenever the page reloads), and one that dropped out asks to choose again.

## D15 — Authentication: device pairing · Decided (2026-12-11)

- **Bootstrap:** the first admin is created by a one-off command run on the server
  (e.g. `docker compose exec api … create-invite --admin`), which prints a pairing code. Only someone
  with SSH access to the server can do this.
- **Pairing (v1):** the admin issues a one-time pairing code (single use, ~10 min, rate-limited) for a
  member. The new device exchanges it for a long-lived **device token**: a random secret stored
  hashed on the server, kept in the Android app's Keystore-encrypted file (D32) or an HttpOnly cookie in the PWA.
- **Sessions:** the device token gets short-lived JWT access tokens and rotates on use. Devices stay
  paired while in use; one unused for more than 90 days is revoked (part 3b). Re-pairing is needed only after
  that, a revocation, signing out, an uninstall, or clearing browser data.
- **Control:** a Devices page lists every paired device per member; any device can be revoked instantly.
  Optional biometric/PIN app lock.
- **Later (v2):** "request access" from a new device. It shows a short code, the admin gets a
  notification and approves after checking the code matches on both screens.
- Google sign-in or passkeys can be added later as other ways to pair.
- **Implemented so far (#14, part 1):**
  - Pairing codes: 8 characters (Crockford base32, shown as `K7QM-2XPF`, 40 bits), valid 10 minutes, single
    use. Typed codes are forgiving: any case, optional hyphen, O read as 0, I and L as 1.
  - Codes are stored as **HMAC-SHA256** with a server key (`Auth:PairingCodeKey`, at least 32 bytes, from the
    environment in production). The hash is unique among unused codes only.
  - A code is claimed with one `UPDATE … RETURNING` statement, so it works exactly once even under concurrent
    redeems. Unknown, used, expired and deactivated-member codes all get the same answer.
  - `POST /api/pairing/redeem` is anonymous by design and rate-limited: 5 attempts per minute per client network
    (an IPv4 address, or an IPv6 /64 block) and 100 per minute in total. The per-network limit is checked
    first, so attempts it refuses don't count toward the total, and only the endpoints marked as pairing
    count. Behind Caddy the client network comes from forwarded headers trusted from Caddy only (D26). The
    device token is returned once, never cached (D28). Accepted risk: someone with about 20 networks can use
    up the 100-per-minute total and block pairing while it lasts (no code leaks: 40-bit codes, 10 minutes).
    Pairing is rare and admin-initiated, so this is acceptable.
  - Development settings (local database, development pairing key) are never published, so a server can't
    accidentally run with the public development key.
  - The admin tool (`Teddy.Admin`) runs on the server: `bootstrap-admin`, `add-member`, `pair-device`,
    `set-role` (#62).
- **Implemented (#14, part 2): sessions, with pending tokens and token families.**
  - `POST /api/auth/token` exchanges the device token for a **15-minute access token** (JWT, HMAC-SHA256,
    `Auth:AccessTokenKey`) and the **device token to use next**. Malformed tokens (not 43 URL-safe
    characters) are refused before any database work.
  - **Pending tokens:** each sign-in returns a *pending* token, and the current token keeps working until
    the pending one is used for the first time. A lost response (app killed, dropped connection) is
    harmless at any time: signing in again with the current token issues a fresh pending token. There is no
    grace period and no time limit.
  - **Token families:** using the pending token promotes it to current and retires the old current token.
    Signing in with the current token again retires any unused pending token. **Every retired token is
    remembered** (`device_retired_tokens`), and **presenting any retired token revokes the device**
    (`revoked_reason = token_reuse`), however long ago it was retired. Whichever of a thief and the real
    device comes back with a token the other has moved past triggers the revocation.
  - **Remaining risk, accepted:** if someone copies the token stored on the device, signs in once and
    stops, the real device's next sign-in with that same token looks exactly like a retry after a lost response,
    so nothing is revoked. Pending tokens make lost responses harmless at the cost of this one case. Mitigation:
    such a sign-in sets `repeated_sign_in_at` on the device and logs a warning, and the Devices view (#14 part 3)
    shows it ("a sign-in was repeated; if that wasn't you, revoke this device"). Closing it takes proof of
    possession: a device key that can't be copied, signing each sign-in. **Decided 2026-12-31 (#33): not built**, the
    risk stays accepted (the user's choice): it takes a token copied from one of the family's own devices, the Android
    app's is encrypted with a key that doesn't leave the phone (D32), and a device can be revoked from Familia at once.
    To reconsider if Teddy gets users outside the family, or browsers offer it everywhere by themselves (Chrome's
    device bound sessions, on Windows only when this was decided).
  - Once a token is well formed, detecting and recording a reuse doesn't depend on the caller staying connected
    (the lookups, the revocation and its commit ignore cancellation). Revocations for reuse are logged as a
    warning with the device and member (never the token), once. `revoked_reason` (`token_reuse`, `admin`, `idle` or `signed_out`) is set exactly when
    `revoked_at` is (check constraint), for the Devices view (#14 part 3).
  - Sign-in locks the device row (`SELECT … FOR UPDATE`), so concurrent sign-ins for one device run one
    after the other and each sees the other's result. A deactivated member's or revoked device's tokens are
    refused without revoking anything new.
  - **Client requirement** (web app #19, Android app): only **one sign-in request at a time** per device.
    Two parallel sign-ins both succeed, and the earlier response's pending token is retired, so using it
    later revokes the device. Store the new device token from each sign-in before anything else. In a
    browser every tab shares the device's cookie, so "per device" means across tabs: the web app signs in
    under a Web Locks lock held until the response is in, and shares the new access token with its other
    tabs instead of each signing in.
  - **Every endpoint requires a valid access token by default**; public ones opt out explicitly (health
    checks, pairing, sign-in, unknown `/api` paths (404), the web app's files; a test lists them). Each request also checks that the device isn't revoked, the member is
    active, and the member's role is still the token's, so revocation, deactivation and a role change take
    effect immediately.
  - Sign-in is rate-limited to 30 requests per minute per client network (client networks come from Caddy's
    forwarded headers, D26).
  - Browser (PWA) clients keep the device token in a cookie: see "#19, part 2" below; apps keep it in their own
    store: "#108, part 2".
  - Idle devices: see part 3b below.

- **Implemented (#14, part 3a): member and device management API.** Admin only (role claim `admin`):
  `GET /api/members` (everyone with their devices: last used, revoked and why, repeated sign-ins),
  `POST /api/members` (adds a member and returns their pairing code; the app can show it as a QR code),
  `POST /api/members/{id}/pairing-codes`, `PUT /api/members/{id}/color` (any active member's colour, from Familia, #91;
  400 for one not in the palette, 409 for a deactivated member), `POST /api/devices/{id}/revoke` (reason `admin`; an already revoked device
  keeps its original reason), `POST /api/members/{id}/deactivate` (also revokes all their devices, in one
  transaction; an admin can't deactivate themselves, so an active admin always remains). Any member:
  `GET /api/me/devices`, and `PUT /api/me/color` (their own colour; 400 for one not in the palette, #91). Unknown ids get 404, refusals 409. Devices are revoked, never deleted, which keeps their
  retired-token history. An admin can't revoke the device they're using (they'd lock themselves out mid-request).
  Audit: each pairing code records the admin device that issued it (`created_by_device_id`) and each device the
  code that paired it (`pairing_code_id`), so Familia shows which device each one was paired from ("Mis
  dispositivos" doesn't have the admins' devices, so it doesn't); every admin action is logged
  with the admin, their device and the target (never a code). Pairing takes a shared lock on the member, so a
  pairing and a deactivation running together can't leave an active device on a deactivated member.
  The screens: D28, "Implemented (#19, part 4)".
- **Implemented (#14, part 3b): idle devices expire.** A device unused for more than **90 days** is revoked
  (`revoked_reason = idle`), so a lost phone nobody revoked doesn't stay paired forever. "Used" means its last
  sign-in (`last_seen_at`; pairing counts as the first use). A phone in use signs in whenever its 15-minute
  access token runs out. The API sweeps every hour (first an hour after startup), and sign-in
  applies the same rule in between, so an idle token never works. Pairing again takes a new code from an admin.
  A failed sweep is logged and retried the next hour.
  - Admins expire too: a lost admin phone is the most valuable one to cut off. An admin whose every device
    expired (say, the only admin after three months away) pairs again from the server, like the bootstrap:
    `Teddy.Admin pair-device` prints a new code.

- **Implemented (#62): promoting and demoting admins.** An admin makes a member an admin, or an ordinary member
  again (`POST /api/members/{id}/role`; Familia: "Hacer administrador" / "Quitar administrador", confirmed first).
  Never their own role; never a deactivated member's; never the last active admin's (or deactivating them), so
  at least one active admin always remains. Setting the role a member already has changes nothing and isn't
  logged.
  - **Admin actions take turns.** Every admin action from the app (adding a member, issuing a code, revoking a
    device, deactivating a member, changing a role) locks the active admins first, then checks again that the
    acting admin is still one and their device still paired. Two admins acting on each other at once (demoting,
    deactivating, revoking each other's devices) can't leave the family without a usable admin: the second is
    refused. The lock is `FOR NO KEY UPDATE` on the active admins and the member the action changes, taken in one
    statement in id order, like pairing's shared locks (and device rows only after member rows), so admin actions
    and pairings wait for each other instead of deadlocking, and inserts that only reference a member (their
    expenses, codes) aren't held up.
  - **A code works only while the admin who issued it is still an active admin, on an unrevoked device.** Codes
    from a demoted or deactivated admin, or from a revoked device, stop working (up to 10 minutes were left), so
    revoking a stolen admin phone also kills the codes made on it. Pairing checks the issuer and their device,
    under shared locks, when the code is used; the codes themselves aren't changed. Codes from the server tool
    have no issuer and are unaffected.
  - **The role is checked on every request**: a token with the old role is refused (401) and the client signs
    in again with the new one, so a demotion takes effect at once. A sign-out refused this way signs in again
    and signs out with the fresh token.
  - **The screens follow a role change** without polling: the web app reads the role from each new access token
    (every 15 minutes while in use, or right after the old one is refused), and when it differs from the one
    shown it reloads `/api/me` and rebuilds the screens, in every tab. So a promoted member gets "Familia" and a
    demoted admin loses it on their next action. How the rest of the data stays fresh is D29.
  - The server tool has `set-role "<name>" admin|member`, for example after the only admin lost their devices.

- **Implemented (#19, part 2): browsers keep the device token in a cookie, and devices can sign out.**
  - Pairing with `platform: web` returns the device token in an **HttpOnly cookie** instead of the body
    (`__Host-budget-device`: `Secure` always, `SameSite=Strict`, lasting 90 days, the idle limit), so the page's
    scripts can never read it. The Android app still gets it in the body. Pairing has no incoming token, so it
    picks the way by platform.
  - The `__Host-` prefix makes browsers refuse a copy set by a sibling subdomain of jhonathann.com, which could
    otherwise plant one that wins and keeps the browser locked out. It requires `Path=/`, so the browser sends
    the cookie with every request here; only sign-in reads it.
  - Sign-in takes the token from the body or, when the body has none (`{}`), from the cookie, and returns the
    next one the same way. A cookie that doesn't work gets 401 and is deleted, so the app shows pairing again;
    a request that sent no cookie deletes nothing, so it can't wipe one another tab just received.
  - Another site can't use the cookie: the browser doesn't send it cross-site (`SameSite=Strict`), and sign-in
    reads only a JSON body, which no form or no-permission request can send (they get 404). A sibling subdomain
    is same-site but another origin: its JSON request needs this server's permission (CORS), which it never gets.
  - **Signing out revokes the device** (`POST /api/auth/sign-out`, with the device's access token): reason
    `signed_out`, its tokens stop working at once, a browser's cookie is deleted, and coming back takes a new
    pairing code. The user chose this over only forgetting the token locally, so nothing usable stays behind
    on a shared computer. It completes even if the caller disconnects (sign out, then close the tab).
  - **Client rules for the screens (#19, part 3):** before signing out, renew the access token if it has run
    out, and show "signed out" only after the 204 (a 401 isn't done); don't offer pairing while signed in (a
    second pairing would leave the first device unused until it expires); warn, without blocking, when the
    only admin signs out of their last active device (getting back in then takes `pair-device` on the server).

- **Implemented (#19, part 3): the web app follows the client rules.**
  - A small script (`Teddy.Ui/wwwroot/auth.js`) sends the requests that use the device's cookie, and
    nothing else: one tab at a time pairs, signs in or signs out (a Web Locks lock); the access token is
    shared with the other tabs (a BroadcastChannel), never stored; another tab signing in or out moves this one
    along. `DeviceSession` (C#) reads what comes back.
  - The access token's expiry is judged by its lifetime as the server counts it (`expiresAt` minus the
    response's `Date`), from when it arrived, so a device whose clock is off still renews on time. It is
    renewed with less than a minute left.
  - **A token the server refuses is forgotten, and the server asked once more** (the shared `ApiClient` does
    this for every screen): refused again means the device is no longer paired, so the app shows pairing in
    every tab. A sign-out whose token is refused counts as done once the server confirms the device is no
    longer paired (revoked meanwhile, or an earlier sign-out whose answer was lost); if the device is still
    paired (the token was stale after a role change), it signs out once more with the fresh token (#62).
  - `ApiClient` sends the token only to the API's own paths: a relative `api/…` path without a `.` or `..`
    segment (encoded or not) or a space or control character, so it leads exactly where it is written. Anything
    else (another site, a scheme, `//`, a dot segment, unescaped text) is refused before anything is sent, as a bug
    in the app (#132): the token can't leave the API even if a path slips past review. Which of the API's endpoints
    a path names still rests on the screens building it from typed values (CLAUDE.md, screen PRs).
  - Pairing whose sign-in failed afterwards shows the retry screen, not pairing: the cookie is set, and
    retrying signs in without a code. A browser already signed in doesn't pair again.
  - A failed renewal later on keeps the screen; only its action fails ("Sin conexión" is for startup).
  - The only admin signing out of their last active device is warned; if that can't be checked, the dialog
    says so.
  - **auth.js is tested in a real browser** (D31, #57): bUnit fakes it. It is kept to transport, lock and broadcast.
- **Implemented (#108, part 2): an app signs in its own way, with the same rules.** `DeviceSession` (what the
  answers mean, and every screen's session) now sends its requests through a transport, `ISessionTransport`: in
  the web app `BrowserTransport` (auth.js, as above), in an app `AppTransport` (`AddAppSession`). `AppTransport` does
  what auth.js does, in C#: the device token lives in the app's store (`IDeviceTokenStore`; on Android,
  `KeystoreTokenStore`, D32) and travels in the request's body (the API's way for apps: #14, part 2, and #19, part 2
  above); one pairing, sign-in
  or sign-out at a time (a lock), the new device token stored before anything else, the access token reused while
  it has more than a minute left, by its lifetime as the server counts it, and a request giving up after 15
  seconds. The turn, the last access token and the store are the device's, not a screen container's
  (`DeviceTurn`, one for the app: Android may build a new container while the old one is still signing in). A refused device token (401) is removed from the store, as the API deletes a browser's cookie, and so
  is a signed-out one. A store that fails doesn't take the app down (the user's choice): a token it can't read
  counts as none for now (pairing, with the token kept, so a passing error clears itself at the next start), one it
  can't save as unreachable (the token it has is still current), one it can't save after pairing as paired but not
  signed in (a retry shows pairing again, as the code is used, or signs in with a token the device had before), and one it can't remove as removed; neither the store's token nor the new one is ever in what the transport hands back. Pairing
  sends the transport's platform (`android`). The app has no other tabs, so nothing is shared or broadcast.
- **Opening with no connection** (#110, part 3a, D6): a device that can't reach the server at startup opens as the
  member it remembers (`DeviceSession.Unconfirmed`), and signs in for real when the connection comes back or the app
  returns to the front; a refused device is then signed out. The device token isn't involved: what is remembered is
  who signed in (`MeResponse`), forgotten on every sign-out, and nothing is remembered while one is under way. In the
  Android app a token the store can't read (a passing error, shown as pairing) forgets it too, so the next start, if
  offline, shows «Sin conexión»; the token, kept, still signs in at the next start with a connection.

## D16 — .NET 10 LTS and the test toolchain · Decided (2026-12-11)

- Target **.NET 10** (LTS, supported until November 2028), not .NET 11 (released November 2026, short-term support).
  Dependabot ignores major-version bumps of .NET packages. Upgrading .NET is a deliberate decision.
- Tests: **xUnit v3** on **Microsoft.Testing.Platform** (`dotnet test` opts in via `global.json`),
  with TRX reports and code coverage from the Microsoft.Testing extensions.
- Every warning fails the build (`TreatWarningsAsErrors`), with the recommended .NET analyzers on.

## D17 — Data model · Decided (2026-12-11)

The schema in [data-model.md](data-model.md): store facts, calculate everything else; UUID v7 IDs;
`numeric` money in COP; a three-table category tree with archiving; per-month budget allocations;
income counted in the month received; movements tied to rubros; accounts optional in the MVP.
Budget transfers between categories are planned for after the MVP.

- **Amended 2026-12-21 (#91): a category has a colour and may be a savings category.** The colour is one of the
  redesign's 14 (the eight its mock-ups use, then the six it offers for new ones), refused otherwise (400 on
  `color`), so every colour reads on the dark theme (the light one shows a darker version of each, D28) and stays
  apart from the status colours. A new category (from the screen, the API or the import) gets the first colour no active category has, the palette starting again when
  all are used; the screen preselects it, and an admin may pick another. When colours came in, the existing
  categories took the palette in the family's order (active ones by their order, then archived ones), with no
  category names in the migration. "Es ahorro" is a switch for admins in the category dialog; every category
  started without it, and more than one may have it. On Inicio a savings category reaching its target shows as a
  goal met (#91, PR 4). The category request may leave both out (an app not yet updated): an edit then keeps them,
  and the edit dialog sends them only when changed, so an untouched one never undoes another admin's change. Colours
  can be added to the palette or reordered freely; removing one needs a migration that moves its categories to
  another. Categorías shows each category's colour as a dot beside its name.
- **Amended 2026-12-22 (#91): a category has a kind instead of the savings flag.** "Del mes" (`spending`, the
  default: meant to be spent each month), "Fondo" (`fund`: money that builds up over months, such as trips, spent or
  not) or "Ahorro" (`savings`). Admins choose it in the category dialog, with a line saying what each means. The
  migration made savings categories `savings` and every other one `spending`, with no category names in it; funds
  are marked by hand. On Inicio a fund is never "Casi al límite" (spending what it built up is its purpose) but is
  "Excedido" past what it has (by half a peso or more, D14), and its figure is what it has now ("En el fondo"). The request's `kind` may be left
  out like the colour (an edit keeps it, a new category is "Del mes"); an app not yet updated sends the old savings
  flag, which is ignored, and reads savings categories as ordinary until it updates. Accepted: this migration drops
  the savings column the running version still reads, so for the seconds between the migration and the new version
  starting, category screens on open devices fail; rolling back means restoring the backup the deploy takes first.
  A fund category is a budget bucket; it doesn't earmark money across accounts (nothing does: D35, «Metas»).
- **Implemented (#20): the category tree API.** Everyone signed in reads the tree (`GET /api/categories`,
  `?includeArchived=true` to include archived items). Admins add, rename, move (renaming and moving are one
  edit: name plus parent), reorder, archive and restore categories, concepts and rubros, and set a category's
  opening balance. Names are unique among active siblings, ignoring case. Archiving cascades and restoring
  brings back what was archived together. A category with a balance can be archived and keeps its balance. A
  move to a parent that isn't there (unknown or archived) is a 409 under `categoryId` / `conceptId`, so 404
  always means the item itself. Archives, restores and opening-balance changes go to the admin audit log
  (renames, moves and reorders don't). The rules are in data-model.md, "Category tree".
- **Implemented (#23, part 1): the budget allocations API.** Everyone signed in reads a month's shares (`GET
  /api/allocations/2026-12`): the active categories in the family's order (and an archived one that still has a
  share), each with its share from 0 to 1, the month the shares come from, and the month's income, so the screen
  can show each share in pesos (and, since #26, when the budget starts, D14). Only admins save them (`PUT`, the whole set at once), and each save goes to the
  admin audit log (`AdminAudit`: member, device, month; no shares), since it changes past targets and the
  carry-over.
  - A month never saved follows the last saved month before it ("copied from"), so a new month starts as a copy
    of the previous plan without anything written by just looking; saving gives the month its own shares (a
    category left out gets 0). Correcting an old month also changes the later months that were never saved.
  - The rules are in Domain (`AllocationShares`), so the form and the monthly view (#26) use the same ones: a share
    is a percentage with up to 2 decimals; the shares in force for a month are its own or the last saved month's
    (`InForce`); an archived category keeps the share it has or drops to 0 (left out or sent as 0), never another
    one. The shares should add up to 100 %: the screen warns, nothing refuses it. Any month from 2000 to a year ahead
    can be read or set (the address is checked by `MonthAddress`, shared with the income API; the service also checks
    a save). "Today" is the UTC date for these rules (`Dates.Today`).
  - Two saves of one month at once take turns (an advisory lock per month), so the month ends with one of them
    whole; the later save wins even if its form was opened before the other was saved (accepted: one or two admins,
    like income edits). A save holds the categories it lists, so archiving one at the same moment waits for it.
    Likewise accepted (#26): the question before moving the budget's start back uses the start as the screen last
    loaded it, so if an earlier month is saved elsewhere meanwhile, a save may move the start without asking (the
    admin audit log still records every save).
  - The month is in the address (`/api/allocations/2026-12`): it is what is read and saved, where income's
    `?month=` filters a list of entries that have their own ids.
- **Implemented (#23, part 2): Presupuesto, the budget screen.** Everyone sees one month at a time ("‹ ›" as in
  Ingresos, `MonthArrows` and `ShownMonth`): the month's income, each category's share in % and its target in pesos
  (`AllocationShares.Target`: income × share, to the cent, a half cent rounded up; the monthly view, #26, uses the
  same), the total, a warning when it isn't 100 %, and where the shares come from ("Presupuesto de este mes", "Sigue
  el presupuesto de noviembre de 2026", "El presupuesto empieza en enero de 2027" before the start (#26), or none saved
  yet). Admins change it with "Editar" (since #91, PR 7, in place: see its amendment): a dialog lists every
  category with its % (typed as a percentage, up to 2 decimals, with "," or "." as the decimal mark, since a
  percentage needs no thousands separator and some phone keyboards only offer "."; what is typed is never rewritten or
  rounded), its pesos and the total as they type, and reminds that later months without their own budget follow this
  one; an archived category can keep its % or go to 0. After saving, the screen shows the month edited. It saves even
  when the total isn't 100 % (a warning, not a rule). If the categories changed meanwhile it closes and the screen
  reloads; a save that got no answer stays open to retry.
- **Implemented (#24): the movements API.** Everyone signed in reads a month's movements (`GET
  /api/movements?month=2026-12`: in the order they happened, each with its rubro's id, and the month's total, net
  of refunds) and logs, edits and deletes any movement: the budget is pooled, and who logged each one is kept
  (`created_by`), with when it was last edited (`updated_at`). Additions, edits and deletes are logged
  (`MovementAudit`: member, device, movement; no amounts), so what a lost phone added can be found; the same now
  holds for income. As with income (#22):
  - A new movement carries its id, a UUID v7 the app makes (data-model.md, principle 2), so a retry, or the offline
    outbox replaying it (D6), saves nothing new (200 with the movement saved before, even if its rubro was archived
    since); the id with other values is refused at the id (409). Income and movements share this (`AppMadeIds`, in
    Infrastructure/Persistence). A retry after the movement was deleted saves it again (accepted; revisit with the
    outbox, D6, whose replays make it likelier).
  - A new movement, or an edit moving one, needs an active rubro; a movement may keep a rubro archived since.
  - Its amount isn't 0: positive for a purchase, negative for a refund (`MovementAmounts`, in Domain so the form
    checks it too); its date from 2000 to a year ahead (`Dates`); merchant and note are optional notes (`Notes`).
  - Deleting is for good. Movements typed in the app are `manual`; the account paid with is left for later (optional
    in the MVP, and accounts have no API yet).
- **Implemented (#25): Movimientos, the movements screen.** Everyone sees one month at a time ("‹ ›" as in Ingresos):
  the movements grouped by day, the newest day first (and within a day the newest logged first), each day with its
  total, and the month's total spent, net of refunds; a refund shows in green with a minus sign. Rubros are named from
  the whole tree, archived items included, so old movements keep their names. "+ Movimiento" opens a dialog:
  - The rubro is found with one search box: every word typed must be in the rubro's name or its path (category ›
    concept), ignoring case and accents; nothing typed lists them all, in the family's order. A new movement, or an
    edit moving one, is offered only active rubros; an edited movement may keep a rubro archived since (shown as
    "(archivado)"). The rubro saved is the one picked from the list: while the text typed doesn't match it, nothing
    can be saved ("Elige un rubro de la lista."), and closing the list keeps what was typed rather than putting the
    old rubro back. Without an active rubro nothing can be added, and the screen says
    so: admins are told to create rubros in Categorías, members that an admin must.
  - The amount is typed without a sign (some phone keyboards have no minus key) and "Compra" (the default) or
    "Devolución" sets it; the preview shows the signed amount.
  - A new movement starts today, or on the 1st of the month shown. "Agregar" saves and closes; "Agregar otro" saves,
    closes and opens a new dialog for the next one at once, on the same day, while the list reloads behind it: each
    movement has its own form, id and retry state. Each addition is confirmed with a short message, and the screen shows the month it was saved in. As in
    Ingresos, a dialog closed after a save that got no answer shows that save's month (`DialogSaves`, shared by both),
    a save that already worked and was then changed says so, and deleting is confirmed first.
  - Accepted: if someone else moves a movement while you edit it, and its old rubro was archived, saving with that
    rubro is refused ("se archivó") each time until another is picked. It needs two people editing the same
    movement at once.
- **Amended 2026-12-22 (#91, PR 5): Movimientos redesigned.**
  - **The list:** the month switcher in the header, up to 1440px wide. A search field (behind an icon on phones)
    finds movements by rubro, merchant or note, ignoring case and accents (`RubroChoices.Matches`, shared with the
    rubro search). Chips filter by category («Todas» and every active one): the filter is kept in the address
    (`?categoria=<id>`, with `?mes=`), so it stays across months and Inicio's «Ver movimientos de {categoría}» opens
    on it; an unknown id shows them all. The search text isn't kept. The total and each day's total are of what
    shows, and a day left empty goes. Each row is tinted with its category's colour (a palette colour only).
  - **Deleting asks nothing:** the movement leaves the list, «Deshacer» shows for six seconds, and only then is the
    delete sent; «Deshacer», or leaving the screen meanwhile, keeps it (nothing was sent). Once sent, «Deshacer»
    goes (it can't undo any more). Each delete has its own «Deshacer», and deletes whose time ends together are sent
    one after the other. On phones a search with text stays in sight, and closing it clears it, so nothing is filtered out of sight. On phones the
    row's menu is a sheet from the bottom that says what it acts on.
  - **The form:** «Compra» / «Devolución» first (real radios drawn as a segmented choice), the amount typed with its
    dots added as the digits come (`MoneyText`, `MoneyField`: «1.250.000», the number keyboard; letters are
    dropped, signs too but for the math of #224, and past 13 whole digits more are ignored; `money.js` keeps the caret after the digits it was
    after, so a digit fixed mid-number stays there), the rubro (the list grouped by category › concept;
    «Recientes»: the last four rubros the member logged movements in that can still be picked, any month, imports
    left out, from the month's answer, `RecentRubros`), the day (Hoy, Ayer or Otra fecha; it starts on Hoy, or on
    the 1st of another month shown, with «Otra fecha»), and the merchant and
    note side by side. On phones the form is a sheet from the bottom. «Agregar» waits for a rubro and an amount.
- **Amended 2026-12-22 (#91, PR 6a): each member has a colour.** The design gives every person one colour on every
  screen (their avatar, their share of the month's income, their card in the income form). It is stored with the
  member (`members.color`), from the members' palette (`MemberColors`): the design's four person colours, then four
  of the category palette's free ones. Existing members took them in the family's order (by name, the deactivated
  last); a new member gets the first colour no active member has, so up to eight start apart. **Each member picks
  their own** (`PUT /api/me/color`, «Tu color» on Mis dispositivos, since #212 «Mi perfil»), any of the eight, even one someone else has (the
  user's choice: nothing is refused or marked as taken); it saves when picked, and the swatches stay usable while it
  saves, so the last one picked is what stays. An admin can change any active member's from Familia (PR 9,
  `PUT /api/members/{id}/color`, logged like every admin action). «Hogar», which isn't a member, has a fixed colour no member can have. The family's names
  (`/api/members/names`) carry each one's colour, and the category dialog and «Tu color» share one swatch picker
  (`ColorSwatches`).
- **Amended 2026-12-22 (#91, PR 6b): Ingresos redesigned.**
  - **The month:** the month switcher in the header, up to 1440px wide, «Nuevo ingreso» on every screen size. A
    «Total del mes» card says how much came in and how many entries («N ingresos»; not the share assigned to
    categories, which Inicio and Presupuesto already say, the user's choice), with each person's share: a bar and a
    card per person ("Ana · 53 %" and their total), in their colour (`MemberColors`; «Hogar» in its own), in the
    family's order and the household last. The shares are whole percentages that always add up to 100
    (`WholePercents`: the largest remainders get the points left, the user's choice); only a sole earner reads
    «100 %» («> 99 %» beside others) and only no income «0 %» («< 1 %» for a tiny share). The entries come in days, the newest first (each day's total beside it),
    each row a round avatar in the person's colour, the kind as its title, who received it under it, and the amount
    in green with a "+". The totals are of what shows.
  - **Deleting asks nothing:** as in Movimientos, «Deshacer» for six seconds, then the delete is sent
    (`PendingDeletes`, shared by both screens); the message names the exact amount with its centavos.
  - **The form:** who received it as one card per person (their avatar and name; the household last), the kind as a
    segmented choice (Salario · Bonificación · Otro), the amount typed tidy (`MoneyField`), and the day as chips: «1
    del mes» (the 1st of the month shown, where a new entry starts, the user's choice; before, today on the current
    month), «Hoy», or «Otra fecha» with a date field (`DayChoice`, shared with Movimientos' Hoy · Ayer). «Agregar»
    waits for an amount. On phones the form and a row's menu are sheets from the bottom.
  - Shared since this PR (budget.css's Screen pieces, `Shell`): days of rows (`day-group`, `list-card`, `list-row`,
    `row-tile`), a row's menu (`RowMenu`), the day chips (`DayChoice`), the form as a sheet on phones
    (`sheet-dialog`), a plain fieldset, a name's initial (`Avatar.Initial`), a person's colour (`PersonColors`) and
    the composition bar's widths (`CompositionBar`); Movimientos uses them too, unchanged to the eye.
- **Amended 2026-12-23 (#91, PR 7): Presupuesto redesigned.**
  - **The month:** the month switcher in the header, up to 1440px wide. «Ingresos del mes a repartir» says the month's
    income with a label for whose budget it uses («Presupuesto propio de este mes», «Usando el presupuesto de {mes}»,
    «Sin presupuesto guardado», or «Antes del inicio del presupuesto» for a month before it starts, the user's choice;
    `BudgetSource` decides it once) and each category's share as a bar in its colour (while editing, as typed: the
    user's choice); a month that uses an earlier one's
    says so in a note (and that editing gives it its own). Each category is a row: its colour, name, a bar as long as
    its share, the % and its pesos; the total says «✓ Todo el ingreso está asignado», or «Faltan N % por asignar ($X)»
    / «Te pasaste por N % ($X)». The budget's answer now carries each category's colour (`AllocationResponse.Color`,
    the user's choice over loading the categories too).
  - **Editing in place** («Editar presupuesto», admins), not in a dialog: a note says what saving does to this month
    and the ones after it; each row has − and + (1 % a tap, stopping at 0 and 100, a typed % kept as typed; on an
    archived category, which can only keep its % or drop to 0, − drops it to 0 and + puts it back, the user's choice)
    and the % can be typed; its pesos
    show as it changes, in purple once they differ from what was saved; the total and what's missing or over show live.
    It still saves at any total (the user kept it a warning, not a rule), and a % typed outside 0–100 says so and is
    never changed (the user's choice over clamping). While editing, the month stays put (the switcher and refresh are
    hidden) and the editor works on the month as it was when editing began; on phones Cancelar and Guardar are pinned
    to the bottom in place of the tabs (`pinned-actions`, a screen piece). A refusal is placed as the dialog placed it:
    one worth retrying with the buttons (pinned with them on phones), gone once a value changes, a change of the categories or of the role ends the editing and the page says why.
- **Amended 2026-12-23 (#91, PR 8): Categorías redesigned.**
  - **The tree:** a legend of the three levels (Categoría › Concepto › Rubro) under the title; a card per category
    with its colour (a small square), name, «N conceptos · M rubros» (the active ones; for an archived one everything in
    it, as it opens to, the user's choice), and its opening balance (in coral when negative); one open at a time (the user's choice). Open, its concepts are cards in a grid (one column on
    phones), each with «N rubros», its rubros as rows and «+ Rubro», then a dashed «Nuevo concepto». Each item's menu
    is Editar · Subir · Bajar, then «Archivar» in amber below a line (still asked first); on phones it is a sheet
    titled with the item's name. Archived items (with «Mostrar archivadas») show quieter (PR 9: the dot faded and the name in grey), with their tag and
    «Restaurar». «Nueva categoría» is a 44px "+" on phones. Its own rules carry the `tree-` prefix.
  - **The form:** a category's colour is offered only among those no other active category has, and its own when
    editing; when none is free apart from its own, all again, so there is always a choice (`CategoryColors.Offered`,
    the user's choice; the server still accepts any of the palette, so an import or two admins at once can share one). An empty name is pointed out only once
    «Agregar» is tried (the user's choice; «Agregar» stays clickable), for concepts and rubros too. The opening balance
    is typed tidy (`MoneyField` with `WithSign`): a minus typed first makes it negative («$ -1.250» pasted too), and a digit
    typed in front of «-5», which once silently turned it positive, leaves it negative (after an amount a minus
    subtracts since #224, so «5-» no longer reads -5); and a «−» beside the field flips it (a phone's number keypad may have no minus; both the user's choice), with
    what will be saved in green, or coral when negative. On phones the form is a sheet.
- **Amended 2026-12-23 (#91, PR 9): Mis dispositivos and Familia redesigned.**
  - **A device** (`DeviceList`, both screens) is a row: a tile with its icon (a phone for the Android app, a globe for a
    browser: nothing stored says whether a browser runs on a phone or a computer, and the user chose not to store it),
    its name and tags («Navegador» or «Android», «Este dispositivo» in purple, «Revocado» in coral), «Vinculado el …»
    (on Familia «desde «…»» or «con un código del servidor») and «Último uso: …», and for a revoked one why and when.
    Revoked devices stay stored (above: they keep the history that catches a reused token), but signing out revokes a
    device too, so they pile up: they fold under «Revocados (N)» after the active ones, quieter when opened (the user's
    choice). Its rules carry the `device-` prefix.
  - **Mis dispositivos:** the title with «Navegadores y teléfonos vinculados a tu cuenta.», «Tu color», the devices in
    a card, and a plain note on who can revoke a lost one.
  - **Amended 2026-12-31 (#212): it is «Mi perfil»** (the user's choice, over a separate settings screen: the colour is
    the person's, not the device's, and the menu doesn't grow). The member's name, «Tu color», «Apariencia en este
    dispositivo» (D28; shown without a connection too) and «Mis dispositivos», at `/profile` (`/devices` goes on
    to it). It takes the old screen's place in the menu, and tapping your name, in the sidebar or in "Más", opens it too.
  - **Familia:** «Nuevo miembro» in a card; an empty name is pointed out once «Agregar» is tried, which stays
    clickable, as in Categorías (the user's choice). A card per member: their avatar in their colour, name, role tag
    (Administrador in purple) and «N dispositivos activos»; «Nuevo código» (a 44px key on phones); and on every other
    active member's card a ⋮ (`SheetMenu`) with «Cambiar color», «Hacer administrador» or «Quitar administrador», and
    «Desactivar» in red below a line (the user's choice: the design shows it only on ordinary members, which would leave
    no way to demote another admin). The colour is picked in a small dialog and saved without asking first; the role
    and deactivation are still confirmed. «Revocar» shows on the active devices but the admin's own. Its rules carry
    the `family-` prefix.
  - **Quieter, not faded:** a revoked device, a deactivated member and an archived item in Categorías no longer fade
    the whole row (the design's 60%), which took their grey text and tags to about 3.3:1, below the 4.5:1 text contrast
    the app keeps (D28, the design's own checklist). Their tile, dot or avatar fades and their name turns grey; every text stays at full strength
    (the user's choice).
  - **«Archivado»** (Categorías, Presupuesto; later «Resumen» and Inicio's «¿En qué se fue?») is the same grey tag, no
    longer MudBlazor's outlined chip (the user's choice: one look for such labels).
  - **Every ⋮ menu** now closes as soon as an item is picked (`SheetMenuItem`): MudBlazor closes it only once the
    item's work is done, so an item that opens a dialog (Editar, Archivar, a question first) left the menu open behind
    it, on every screen with one.

## D18 — Reviews before every pull request · Decided (2026-12-11)

- Three project review agents (`.claude/agents/`): `code-reviewer` (correctness and data integrity),
  `security-performance-reviewer`, and `design-reviewer` (code design, added by D25). All run on every
  branch before its PR (except docs-only PRs, D22, and the lighter tiers of the 2026-12-21 amendment below);
  results go in the PR's
  Review section. The user decides blockers, majors, decisions, accepted risks, and anything that changes what
  users can do or see, what data is kept, the API contract for valid requests, or who may do what; other minors
  and nits get the recommended fix, reported in the PR, when there is one clear best option, including fixes for
  input that already fails or breaks a rule already written in the docs. If a finding fits both, the user decides. Findings left unfixed are noted in the PR with the
  reason. (Amended 2026-12-12 and 2026-12-19; the exact lists are in `CLAUDE.md`, step 3.)
- **Amended 2026-12-19 (after one round, the review loop costs more than it finds):** one re-review round, only
  after a redesign or a fix touching data integrity, concurrency or a security-relevant area (the list and the
  routing are in `CLAUDE.md`, step 3), reporting everything but nits; its blockers and majors still go to the
  user. After it, a fix touching a security-relevant area gets one more security pass on its own diff, whose
  findings go to the user rather than to another review, and the fixes made after it are marked in the PR as not
  reviewed by an agent. An unfixed security finding is never described in
  detail anywhere public (issue, PR, commit, comment, `docs/`). Each test for a business rule, decided edge case
  or review fix is checked to fail without it, and fixes repeat the build, coverage and mutation checks.
- **Amended 2026-12-21 (#91, a redesign of every screen; most of it is look, not logic):** two lighter tiers.
  A **cosmetic** PR (styles, the theme, and markup whose C# doesn't change, not even an expression in it; nothing under `Auth/`, no file taken
  from outside, nothing security-relevant, nothing a screen shows, says, checks, links to or saves changes) gets no
  review agents: it is checked by hand against those limits, for contrast, focus and labels, and for real-looking
  data. A **screen** PR (only `Teddy.Ui`, outside `Auth/`, with no scripts, and not the files that send the
  device's token or wire up the app; no raw HTML, JavaScript calls, links built from data, direct HTTP or logging, nor
  anything that reads or changes the device's sign-in (beyond who is signed in and their role); no change to what a
  role sees or may do; no Contracts, API, data or other security-relevant area; a field's check on a screen counts as
  screen work only when the API already enforces the same rule) gets `code-reviewer` and `design-reviewer`, and a re-review only after fixing a
  blocker or major. Anything else gets all three, as above. The tier is judged on the final diff, the larger one
  when unsure, and a fix that moves a PR into a larger tier brings that tier's missing agents onto the whole branch.
  The user's decisions are the same in every tier. (The exact limits are in `CLAUDE.md`, step 3.)
- **Amended 2026-12-24 (#107, the Android app shows the same screens, D32):** in the app the screens' code runs
  natively, and a change that looks like style alone could make it load or open something outside, or reach the
  phone. So the screen tier became two allow-lists, which a new kind of risk can't slip past as a ban list's gap can:
  the files a screen PR may change (the Ui's `.razor` and `.cs` outside `Auth/` and `Updates/` and the files that wire
  the app, `budget.css`, the `Branding/` art, the Ui tests, docs: no project, build or package file), and what the
  screens' code may use (System basics, Blazor's components, MudBlazor's components and dialogs, Contracts, Domain,
  the Ui's own code, and of the sign-in only who is signed in, their role and the session's state; so no network,
  file, process, interop, reflection or JavaScript API; and an API path holds only typed values, text only escaped in
  its query, since the client sends the device's token with it). Neither lighter tier takes an address but a relative one
  inside the app, an SVG or HTML string given to a component, `host.css`, or anything that could hide, cover or move
  the update or error bars (D33 relies on the update bar).

  The pages' content security policies limit only what a page itself loads: not the C# in the app, and not links,
  which in the app open other apps. So these limits, not the policies, keep such a change in front of the security
  reviewer. The Android project, `Updates/`, the bars, both pages and their policies, the build's own files
  (`.props`, `.targets`, `NuGet.config`, `.editorconfig`, every `global.json`) and `Shell/SiteAddress.cs` join the
  security-relevant areas, which `CLAUDE.md` now lists one per line. The cosmetic tier's theme file may change only
  theme values.
- GitHub CodeQL default setup scans C# and workflows on every PR.
- `CLAUDE.md` at the repo root holds the working agreement every Claude session follows.
- Reviews are a second pair of eyes. Database constraints and tests remain what guarantees data integrity.

## D19 — 100% test coverage from the start · Decided (2026-12-11)

- Production code must keep **100% line and branch coverage**. `scripts/coverage.sh` enforces it in CI.
- Excluded: test projects and generated code. `[ExcludeFromCodeCoverage]` only with a justification,
  checked in review.
- Coverage is a floor, not proof of correctness: reviews also check that tests assert meaningful behavior
  and cover edge cases.
- Revisit (with a recorded decision) if a threshold starts forcing low-value tests, e.g. compiler-generated
  branches.

## D20 — Database implementation · Decided (2026-12-11)

- **PostgreSQL 18** (`postgres:18-alpine`) for local development (Docker Compose, port 5433) and tests.
- **EF Core 10 + Npgsql**, snake_case names via EFCore.NamingConventions. Entities live in Domain;
  table configuration and migrations live in Infrastructure.
- **Migrations are applied explicitly**, never automatically at API startup: locally with
  `dotnet ef database update`, on the server by the deploy step `Teddy.Admin migrate` (D26).
- **Tests run against a real PostgreSQL** started by Testcontainers (one container per test project,
  each test in a rolled-back transaction). They also verify that migrations match the model.
- The API refuses to start without a connection string.
- **Health endpoints:** `/health` (liveness) is public and never touches the database. `/health/ready`
  (readiness) runs `SELECT 1` with a 3-second timeout and is for the deployment's internal checks only;
  the reverse proxy doesn't expose it.
- Every timestamp is saved as UTC (a converter handles other offsets).

## D21 — Mutation testing · Decided (2026-12-11)

- **Stryker.NET** mutates the Domain project, where the business rules live. Infrastructure is covered by
  the database tests, and mutating EF configuration adds little.
- **On PRs** that change Domain code, its tests, or the mutation setup (tool versions, the workflow, build
  settings): report only, never blocks. Usually only the changed code is mutated; a change to the test
  project's non-C# files (its csproj or `stryker-config.json`) makes Stryker mutate all Domain code.
- **Weekly on `main` and on demand:** all Domain code, failing below the break threshold (80%) in
  `stryker-config.json`. String-literal mutations (exception messages) are excluded.
- Surviving mutants are presented with the review findings; the user decides which get a test.
- First baseline: 64.71% (11 of 17 mutants killed in `CarryOver`), despite 100% line and branch coverage.
  After four boundary tests and excluding message mutations: 100% (15 of 15).

## D22 — Planning and review rules · Decided (2026-12-11)

- Work is tracked as **GitHub issues**, grouped in one **milestone per roadmap phase**. PRs close their issue.
- **Small PRs:** one reviewable slice each.
- **Docs-only PRs** skip the review agents; the session scans their diff for real-looking data: names, amounts, account or card numbers, emails, phone numbers, addresses or server IPs, or pasted bank messages, and for secrets (D12)
  instead, and says so in the PR (amended 2026-12-19). Docs-only means every changed file is under `docs/` or is `README.md`. Changes to
  `CLAUDE.md`, `.claude/` (the review agents' own instructions) or `.github/` are always reviewed.
- **Dependabot:** patch and minor updates merge once CI is green. Exception: developer tools in
  `.config/dotnet-tools.json` (Stryker, ReportGenerator, dotnet-ef), and `Microsoft.Playwright` (an update makes each
  developer machine download a new browser that nothing checks against a hash, D31), run on developer machines, so their
  release notes get a look first. **Major updates need a recorded decision first.**
- **PR titles** (Conventional Commits, D11) are enforced by the required `pr-title` check
  (`scripts/check-pr-title.sh`), and Dependabot titles its PRs `chore(deps): …` to match.
- **Workflow actions are pinned to a full commit SHA**, with the release as a comment
  (`actions/checkout@<sha> # v7.0.1`): a tag can be moved to other code, a SHA can't. Dependabot updates
  the SHA and the comment together. `build-and-test` runs `scripts/check-pins.sh`, which fails on any
  action that isn't pinned this way, on a SHA that isn't the commented release in the action's own
  repository (a commit from a fork would pass a format check), and on an image without a digest (D26).
  The cost: Dependabot's *security alerts* only cover actions pinned to a version tag, so a fix for a
  pinned action arrives as the weekly version-update PR, not as an alert.

## D23 — Hosting: Oracle Cloud Always Free · Decided (2026-12-11)

- The server (Caddy, API, PostgreSQL in Docker Compose) runs on an **Oracle Cloud Always Free** Arm VM
  (Ampere A1, up to 2 OCPU / 12 GB under the mid-2026 limits): $0, with room for a small AI model later.
- **Home region: Bogotá** (`sa-bogota-1`), closest to the family. It's fixed at signup, and Always Free
  resources only exist there. A free-tier account rarely gets Arm capacity in Bogotá ("Out of capacity");
  after the Pay As You Go upgrade it was available at once. Not the AMD micro VM: 1 GB is too small, and the
  image is built for Arm.
- **Implemented (2026-12-15):** a VM.Standard.A1.Flex with 2 OCPU and 12 GB, Ubuntu 24.04, in a VCN from
  Oracle's "VCN with Internet Connectivity" wizard; setup in docs/deployment.md.
- **Safeguards:**
  - The account is upgraded to **Pay As You Go** so idle Always Free VMs aren't reclaimed; usage stays
    within the free limits ($0), with a **$1 budget alert** to catch any charge.
  - **Backups are stored outside Oracle** (D27: Backblaze B2). If Oracle reclaims the VM or closes the
    account, the same Compose setup is restored on **Hetzner** (the fallback), and the domain (#13) makes
    the move invisible to the apps.
- Alternatives considered (see architecture.md): Google Cloud e2-micro (1 GB, too tight), Hetzner
  (~€6/month, the fallback), a home server (none yet).

## D24 — Domain: jhonathann.com · Decided (2026-12-11)

- **`jhonathann.com`**, registered at **Cloudflare Registrar** (at cost, ~$11.17/year, same price at
  renewal), with DNS on Cloudflare's Free plan. Auto-renew on; two-factor authentication on the account.
- A personal domain rather than an app-specific one: the budget app gets a subdomain,
  `budget.jhonathann.com` (D26), and future projects can get their own.
- Keeping the same address matters: installed web apps and device pairings are tied to it, so changing
  domains means reinstalling and re-pairing every device. If the domain is ever replaced, the old one is
  kept for a few months so it can't be taken over while old installs still point to it.
- If a renewal payment fails, the app becomes unreachable by name (the data is unaffected) until the
  domain is renewed, typically with about a month of grace plus a redemption period.

## D25 — Code structure: layers × features · Decided (2026-12-12)

- **Layers, dependencies point inward:** `Domain` (entities and rules) ← `Contracts` (the requests and responses:
  HTTP, and the import files, D30) ← `Infrastructure` (EF Core, Postgres, and the services that use them) ← `Api` and `Admin`
  (HTTP and the server tool). Domain and Contracts use nothing but
  .NET itself, so the apps (D4, D5) can share them; the apps (`Ui`, the shared screens, and `Web`, the
  browser app, D28) reference Contracts and Domain, never Infrastructure or Api; the architecture tests check it.
  The Android app (`Mobile`, D32) references only `Ui`.
  The import reader (`Import`, D30) is a local tool on the same footing: Contracts and Domain only. Contracts also
  holds the import requests it writes, which the admin tool reads (#27), so the admin tool references Contracts too.
- **One folder per feature in every layer:** `Teddy.<Layer>.<Feature>`, e.g. `Domain/Categories`,
  `Infrastructure/Categories`, `Api/Categories`, `Contracts/Categories`. Like a Django app, a feature keeps
  its models, queries and endpoints together; unlike one, the parts sit in their layer's project. The member
  feature is the one naming exception: `Domain/Members`, with its use cases in `Auth` elsewhere. Shared
  plumbing has its own folder: `Infrastructure/Persistence` holds the one `DbContext`, every entity
  configuration and the migrations, and `AppMadeIds`, the insert-once step for rows whose id the app makes (income,
  movements, account records, the savings split's calculations); `Domain/Colors` holds `Palettes`, the rules every colour palette follows (one of its colours, stored
  in upper case; a new item takes the first one free), for `CategoryColors` and `MemberColors` (#91); `Domain/Refusals` (from #20) holds the shared refusal errors, `Names`, the rule for typed names (no control or zero-width characters: `HiddenCharacters`), `Amounts`, the rule for typed money amounts (`numeric(14,2)`), which the screens check their forms with too, `Notes`, for optional notes and a movement's merchant (at most 200 characters; line breaks and tabs but no other control or zero-width characters, which the database can't always keep or which make two names look alike), and `Dates`, for typed dates (2000 to a year from today; an account's value to the family's today, UTC−5, #178);
  `Domain/Rounding` holds `WholeParts`, a whole shared in whole parts that add up to it (the screens' percentages, the savings split; #183);
  `Api/Hosting` holds the API's host setup and middleware (forwarded headers, security headers, serving the web
  app, and `ErrorResponses`, which writes every error); `Ui/Shell` holds the app's root, layout, menu, theme and the services the
  screens need, and what several screens share (the month arrows, `ShownMonth` and `MonthScreen` (the base of the month screens, #91), `DialogSaves`, `DateInput`,
  `AmountInput`, and the amount field typed tidy, `MoneyText`, `MoneySum` and `MoneyField`, the colour picker, `ColorSwatches`
  with `ColorNames` and `Swatches`, deleting with «Deshacer», `PendingDeletes`, a ⋮ menu as a sheet on phones, `SheetMenu` (a row's,
  `RowMenu`; the category tree's items; Familia's members) with its items, `SheetMenuItem`, each screen's tab title,
  `ScreenTitle` («Inicio · Teddy», from `AppName`, #108), and the day chips, `DayChoice`, #91); `Ui/Outbox` holds the
  device's outbox (D6: what is kept offline and sent later, the movements' now, parsed captures' with #113), and
  `Ui/Capture` what the phone captures (D7: the apps noted and switched on, the notifications kept, only on the phone).
  Namespaces follow folders (IDE0130).
- **Features share the database, not their rules:** any Infrastructure service may query any table through
  the shared `DbContext`. A read that spans features belongs to the feature that owns the screen (the
  monthly view is Budgeting's). What stays private is another feature's rules and helpers: call its service
  or Domain code instead of copying them. A feature's query helpers that encode its rules (`OccurredIn`,
  `ReceivedIn`, `InFamilyOrder`) are internal to Infrastructure and reused by other features, never rewritten.
- **Thin endpoints:** an endpoint checks the request's shape (required fields, ids, enums: 400), calls one
  Infrastructure service, and maps the result. Business rules (lengths, uniqueness among active rows, an
  archived parent, percentages) live in Domain or the service, once. Services refuse with a small shared
  set of errors (not found, conflict, invalid with a field name) kept in one shared Domain folder
  (`Domain/Refusals`), and the API maps them to problem responses once, in one middleware
  (`Api/Hosting/ErrorResponses`), so handlers have no try/catch and their typed results list only successes
  plus `ValidationProblem` (an architecture test lists the two that answer with a problem on purpose:
  pairing's one answer for every bad code, and sign-in's refused token). A request gets one refusal: the
  first rule it breaks (screens check their forms before sending). **Implemented (#20, part 1):** `Domain/Refusals` has `NotFoundException` (404), `ConflictException`
  (409) and `InvalidValueException` (400, with the request field, shown like a validation problem), and
  `Names`, the one rule for typed names (trimmed, 1 to 100 characters, no control or zero-width characters; since #178,
  so two names that look the same are the same: any other kind of space becomes a plain one and a run of spaces one,
  every invisible character is refused by its Unicode kind (an emoji's joiner and selector only inside an emoji), and
  a Spanish letter written with a separate accent becomes the one letter, other combinations staying as typed since the
  server has no language data), which the screens use for their limit
  too. A conflict can name the request field that caused it (a name already taken), and then
  carries the message under that field like a 400, so a form shows it there; other conflicts are a plain 409.
  `ErrorResponses` is a small middleware, not ASP.NET's exception handler, which would clear the security and
  no-store headers from the response. It also turns any other failure into a 500 problem with no details,
  logged (in Development it is passed on to the developer error page), and writes these problems as JSON whatever
  the request accepts. (Errors without a body, such as 401, 403 and 429, still get theirs from
  `UseStatusCodePages`.) The member and pairing endpoints have no try/catch left, and the server tool prints any
  refusal's message.
- **Every error is a problem document,** including ones without a body (a request body that can't be read,
  401, 403, 429), with no exception details outside Development.
- **The API and the admin tool never use EF Core directly:** queries live in Infrastructure services, in one
  place, reusable by both, and tested next to their service. Services don't hand out `IQueryable`.
- **What services return:** a read for a screen returns that screen's `*Response` records directly
  (Infrastructure references Contracts), so a shape is defined once, not as a read model plus a copy. Writes
  return what their callers need (a new pairing code, an id).
- **Contracts are sealed records named `*Request` / `*Response`** (HTTP's, and the import file's, D30), built from simple values (strings,
  ids, numbers, dates), Domain enums and other contracts. Never an entity, which would allow over-posting
  and leak fields like token hashes (D15). Enums travel as snake_case strings (`ContractJson`), produced by
  the same rule as the database's names (`EnumColumns`); numbers and combinations are refused. Handlers return typed results
  (`Results<Ok<XResponse>, ValidationProblem>`), so every response type is known and checked.
- **No abstraction without a second use.** No interfaces with one implementation: tests use the real
  thing (Postgres in a container, `FakeTimeProvider`). SOLID is a goal for the reviewers, not a checklist:
  one job per class, rules in one place, no speculative layers.
- **Enforced:** architecture tests (`ArchitectureTests.cs` in `Teddy.Api.Tests`,
  `Teddy.Admin.Tests` and `Teddy.Import.Tests`, rules in `Teddy.Testing/ArchitectureRules.cs`) check the mechanical
  rules on the compiled code: Domain and Contracts use only .NET, references point inward, no EF Core or
  `DbContext` in the API, the admin tool or the import reader, feature folders, and every request body and response is a
  contract. If rules ever need type-by-type checks across features, add ArchUnitNET then. A third review
  agent, `design-reviewer`, checks what tests can't see (responsibilities, duplication, naming,
  consistency, needless abstraction), with findings decided by the user like the other two (D18).

## D26 — Deployment: budget.jhonathann.com, Caddy, deploys over SSH · Decided (2026-12-12)

- **Address: `budget.jhonathann.com`,** one name for the web app and the API (same origin: no CORS, and the
  PWA's cookie stays first-party). Changing it later means re-pairing every device (D24).
- **Cloudflare DNS only** (no proxy): an `A` record to the VM. Caddy gets the Let's Encrypt certificate and
  sees each client's real address; nothing between the phones and the server decrypts the traffic. The
  server's IP is public, which is fine with only 80/443 and SSH open. An `AAAA` (IPv6) record later needs an
  IPv6-enabled Compose network first, or every IPv6 client reaches Caddy as one Docker address.
- **Docker Compose on the VM:** Caddy (HTTPS, the only public service) → API → PostgreSQL, the database only
  on an internal network. Of the health checks, Caddy exposes only `/health` (D20).
- **One image for the API and the admin tool** (the API is the entrypoint, the admin tool is beside it), so
  the migrations always ship with the code that needs them. The runtime is chiseled (no shell or package
  manager) and runs as a non-root user; the image is cross-compiled for the server's Arm CPU. Base images
  are pinned by digest, and Dependabot proposes each .NET 10 patch as a PR, so runtime security fixes are
  reviewed and deployed like any change. CI builds the image on every PR.
- **Migrations run once per deploy, before anything running is replaced** (so a failure leaves the current
  version serving): `Teddy.Admin migrate` (D20), not an EF
  migration bundle. It uses the same configuration and code path as everything else, runs in the test
  suite, and needs no separate per-CPU build. It needs the connection string and the pairing-code key. It stops the deploy
  with exit code 3 on a database error, and 4 if the database is ahead of the image (after a rollback, the
  older API would run against a schema it doesn't match).
- **Client addresses:** the API trusts `X-Forwarded-For` from Caddy's network only, one hop
  (`ReverseProxy:Network`), so each client network (an IPv4 address or an IPv6 /64) keeps its own rate
  limit instead of all sharing Caddy's. It refuses to start outside Development without the setting, or
  with a network wider than /8 (IPv4) or /16 (IPv6). Caddy's network has a pinned subnet and Caddy a fixed
  address, the API publishes no port, and nothing else joins that network. Caddy replaces client-sent
  forwarded headers; turning on the Cloudflare proxy or Caddy's `trusted_proxies` means revisiting this.
- **Deploys: GitHub pushes over SSH.** After CI passes on `main`, the Deploy workflow builds the image from
  that commit, publishes it to GitHub Container Registry (a public package, like the repo, so the server
  needs no registry login), then connects to the server and deploys it by digest. One deploy at a time,
  only the latest commit on `main` (re-running an old CI run can't roll production back), and not
  automatically when `deploy/` changed since the last deploy: the server's copy of those files is updated
  by hand first, then the deploy is run by hand. **Amended 2026-12-22 (#96):** such a held deploy fails the run
  once the image is published (red, with an email naming the commit whose files to copy and the checklist), and
  every later merge fails the same way until released; it only warned on a green run before, and four merges went
  undeployed unseen. A manual run asks for the commit whose `deploy/` files are on the server and deploys only if
  `deploy/` is the same there as in the commit it deploys, so a `deploy/` change merged meanwhile can't be lost. The user chose this over the server pulling images with SSH only over Tailscale
  (immediate deploys, no extra service), accepting port 22 open to the internet. Mitigations:
  - The deploy job uses a GitHub environment (`production`) that only `main` can deploy from, so the SSH key
    and the pinned host key are secrets no other branch's workflow can read. Every merge deploys without
    an approval step (the user's choice). For runs triggered by CI (`workflow_run`), which always count as
    `main`, the workflow's own conditions (a passing push to this repository's `main`) are the gate. Minimal job permissions, plain
    `ssh` (no third-party SSH action).
  - The key belongs to a dedicated `deploy` user, restricted (`restrict,command=…`) to one root-owned script
    run through `sudo`. The script accepts only an image digest (`sha256:` + 64 hex characters), builds the
    image reference itself, and never passes input to a shell. `deploy` isn't in the `docker` group (that
    would be root).
  - SSH: key-only (`AuthenticationMethods publickey`), no root or password login, `AllowUsers` limited to
    `deploy` and the admin, a separate ed25519 key for deploys, and automatic security updates that also
    restart sshd.
- **Secrets** live only on the server, in env files owned by root (mode 0600, `/etc/budget`) that Compose
  reads; never in the repo or an image.
- **Containers are locked down:** the API and the admin tool run as the app's user whatever the image says,
  read-only, with no capabilities. Caddy and PostgreSQL drop what they don't need. Only Caddy can reach
  the internet; the API and the database have no route out. Container logs are rotated, and Docker's own
  packages update themselves with the OS (they're the boundary between a container and the host; the
  containers restart on the new version within seconds).
- **Two limited database roles:** `budget_owner` owns the schema and is used only by the admin tool
  (migrations, admin commands); `budget_app` (the API) reads and writes rows but can't change the schema.
  The superuser is for setup only. A SQL bug in the API can't alter the database's structure or run
  commands in its container. A bad image runs migrations as the owner, so against that the container
  restrictions and code review are the protection, not the roles. Accepted: the API's role can write to
  EF's migration history table; at worst that blocks deploys (exit code 4), it exposes nothing.
- **The Compose file and Caddyfile are fixed on the server** (copies of `deploy/`, installed by the admin
  from a known commit, docs/deployment.md). A deploy only chooses the image digest. If they came with each
  deploy, anyone who could publish an image could change them (for example, mount the host's disk) and
  take over the server; this way a bad image still runs only as the app's non-root user, read-only, with
  no capabilities and no published port. Dependabot keeps their pinned images (Caddy, PostgreSQL) patched;
  a PostgreSQL major is a decision (it needs a dump and restore).

## D27 — Backups: restic to Backblaze B2 · Decided (2026-12-12)

- **Nightly `pg_dump`, run by restic itself** (`restic backup --stdin-from-command -- pg_dump …`, restic
  0.17+), encrypted and deduplicated, stored in **Backblaze B2**: 10 GB free, and a different company from
  both Oracle (the server) and Cloudflare (the name), so one account problem can't take the server and its
  backups together (D23). restic checks the dump's exit code, so a failed dump never becomes a snapshot.
- **Retention:** 7 daily, 4 weekly, 12 monthly snapshots.
- **A compromised server can't destroy the backups:** the server's B2 key can't delete files, and the
  bucket keeps deleted or overwritten files for 30 days. Pruning old snapshots (`restic forget --prune`)
  runs from the user's own machine, with a separate key that can delete. `restic check` runs weekly.
- **Also before every deploy's migrations** (when a version is already running), so undoing a bad
  migration loses minutes of data, not a day. A failed backup stops the deploy before anything changes.
- **Each snapshot is tagged with the running image,** so a restore deploys code whose migrations match the
  data (`migrate` refuses a database ahead of its image, D26).
- **restic runs on the host** (the official release, its checksum pinned in docs/deployment.md; Ubuntu's
  package is too old for `--stdin-from-command`), from systemd timers, under the deploy lock, so backups,
  restores and deploys never overlap. The database containers have no route out (D26), so the host does
  the upload.
- **Restores are a tested script** (`restore-budget`): it checks the dump is complete, backs up the current
  state first, and restores in one transaction into an emptied schema as the schema owner (never the
  superuser, whose rights the dump's content must not get), then deploys the snapshot's image.
- **Pruning** uses a delete-capable key created for that session only, deleted afterwards.
- **Deferred by the user:** the alert when no backup lands in 48 hours (#47, a later phase).
- **Implemented (#48, 2026-12-15):** a private bucket in B2 (US East), Object Lock off, prior versions kept
  30 days, daily caps of $0. The server's key (`listBuckets,listFiles,readFiles,writeFiles`, that bucket
  only) was made with Backblaze's tool signed in with the master key, which was cleared afterwards. Checked
  on the server: a backup to B2, no locks left behind (restic hides them without delete rights), the dump
  read back from B2, `restic check` clean. The interim repository on the VM's disk was removed.
- **The restic password** is on the server (a root-only file: the nightly job needs it) with a copy in the
  user's password manager, so the backups can be restored when the server is gone. It protects the
  backups if Backblaze or the B2 account leaks; someone who controls the server can read the live database
  anyway.
- The restore procedure is written down (docs/deployment.md) and was tested end to end on a local repository
  (#16); against B2, reading a snapshot back was checked (#48).

## D28 — Web app: Blazor WebAssembly served by the API, MudBlazor, Spanish · Decided (2026-12-12)

- **The API serves the web app's files** (the Blazor WebAssembly PWA, D5), so the image carries the web app
  and one deploy updates both; the app and the API share one origin (D26).
- **Dialogs** (#142) close when the page's path changes (leaving a screen), cancelled, and stay open when only the
  address's query changes (a screen writing its month, `?mes=`). MudBlazor's own rule is the same except at the start:
  until the address first changes it takes any change for leaving, which closed a form opened just before a screen
  wrote its month. So the screens open every dialog through `AppDialogs` (`AskAsync`, `OpenAsync`, `ConfirmAsync`),
  which opt out of MudBlazor's rule, and `AppDialogProvider` closes them itself; a source check holds it, and a test
  notices when MudBlazor fixes its rule (then the workaround can go).
- **The phone's keyboard** (#136): the page resizes for it rather than being covered (the viewport's
  `interactive-widget=resizes-content`, which Chrome on Android follows; without it the keyboard covers the page). A form
  (a sheet on phones) then sits above the keyboard, its fields scrolling and its buttons in view, since a dialog is
  never taller than the visible height (on phones a sheet is capped by its container, which follows the keyboard at
  once; MudBlazor's own cap lags behind it and hid a field low in the form, #143; a tall sheet may reach the top of the
  screen, the user's choice); a list that opens from a field (the rubro search) opens upward when there's no room
  below. The Android app's web view also loses its own scroll to the field when the window resizes, so a small script
  (`keyboard.js`, both pages) brings the focused field of a form back into view after each resize (#143). The bars
  fixed at the bottom (a screen's pinned actions, the new-version bar) ride above the keyboard too, so the page keeps
  their height free when it scrolls a field into view (`scroll-padding-bottom`). The tabs step aside while it's up
  (#139), so a search or a field outside a form keeps their 84 px: `keyboard.js` marks the page while a text field has
  the focus and the window is more than 150 px shorter than with no keyboard at that width (both: a field focused with
  no keyboard, as after the back gesture closes it, or a shorter window with nothing to type in, leaves the tabs). The
  height a resize brings with nothing typed in is the one measured from, so a split screen entered then isn't taken for
  the keyboard (entered while typing, it can't be told apart: the tabs come back when the field loses the focus); each
  width keeps its own, so the phone turned with the keyboard up still hides the tabs (a width first met while typing
  keeps them until the keyboard closes and opens again). The new-version bar then drops to the bottom edge, still showing (the user's
  choice: only the tabs hide), and the tabs come back as soon as the keyboard closes. The Android app: D32.
- **API endpoints live under `/api`** (`/api/auth/token`, `/api/members`, …). Outside it there are only the
  health checks (`/health`, `/health/ready`, D20) and the web app, which answers every other path and shows
  its own "page not found"; a file that doesn't exist (`/favicon.ico`) gets 404. An unknown `/api` path, or a
  known one with the wrong method, gets the API's 404 problem, never the app. The app's files
  are public; everything under `/api` needs a signed-in device unless it is marked anonymous (D15). An
  architecture test fails on any API endpoint outside `/api`.
- **Every `/api` response is marked `Cache-Control: no-store`**, errors included: they carry secrets (device
  tokens, pairing codes) or a family's financial data, on devices that may be shared.
- **Screens use MudBlazor** (MIT; Material Design, mobile-friendly forms, tables, dialogs and date pickers),
  in the shared Razor class library (D5). Plain HTML and CSS components fill any gap it leaves.
- **The screens are in Spanish only**, written directly in the components. Code, docs and commits stay in
  English. Adding another language later means moving the texts into resource files then.
- **Components are tested with bUnit**, under the coverage rule of D19.
- **The API sets the browser security headers** on every response: a security policy (CSP) allowing only this
  origin's files, no inline scripts, WebAssembly, and inline styles (MudBlazor sets them), with no framing;
  no handle for pages that open the app; and camera, microphone and location off (pairing QR codes are scanned
  by the phone's own camera app, #19 part 4). So `index.html` names its files plainly, without the build's
  placeholders (an inline import map, fingerprinted names).
- **New versions are offered, not forced** (D13): the offline worker serves the app from its cache, so when
  a new version is ready the app shows "Hay una versión nueva · Actualizar", and tapping it switches and
  reloads. It checks for one whenever the app comes back to the screen.
- **Implemented (#19, part 1): the shell.** `Teddy.Ui` (layout, menu, home and "page not found",
  the theme, with the device's own fonts until #91) and `Teddy.Web` (the installable PWA that mounts it).
  `index.html` and the service worker are revalidated (`no-cache`), fingerprinted files are cached for good;
  the offline worker caches only the Spanish (Western) globalization data and never `/api`.
- **Implemented (#58): the offline worker serves only the published files, as published.** A script that once got
  onto the page can write to the worker's cache (before #58, the security headers the worker added back to its pages
  stopped an injected inline script, nothing more): before serving a cached file, the worker checks its
  SHA-256 against the manifest the build publishes with it (`service-worker-assets.js`, which comes with the
  worker's own script, out of a page's reach), every time, and serves only that checked body, with status 200, the
  content type it picks by the file's extension, and the two headers the reverse proxy adds to everything
  (`nosniff`, `Referrer-Policy: no-referrer`; pages also get the API's security headers): nothing else stored beside
  it (a script could store a redirect or another type next to a published body) is used. A missing, altered or
  unreadable file is fetched again, the browser checking it against the same hash, and kept (if it can't be kept,
  storage full say, it is served anyway and fetched again next time); offline, or if the server doesn't have the
  published one, the request fails rather than serving what was in the cache. Anything else in the cache is ignored, and a file that
  wasn't published, or isn't kept for offline use, isn't kept. Checking costs little: 12.7 MB (82 files) hash in
  about 7 ms on a PC and 57 ms at a slow phone's speed (Chromium with its processor slowed 6×). A launch from the
  cache took about 0.25 s longer at 4× (2.29 s → 2.55 s, warm), mostly because Chromium keeps compiled code only for
  responses served straight from its cache, not for rebuilt ones (accepted, the user's choice over checking the
  stored headers and serving the cached response). Nothing remembers a check (that would leave a file swapped after
  it unchecked).
- **Amended 2026-12-21 (#91): the dark redesign brings its own fonts.** The theme is the redesign's dark palette
  (`BudgetTheme`, MudBlazor's dark mode), with Inter for text and Space Grotesk for headings and money, instead of the
  device's fonts: the money figures and headings are much of the design. Both are served with the app from the Ui
  library (`wwwroot/fonts`, so the Android app gets them too), never from another site (the security policy keeps
  `font-src 'self'`): Fontsource's variable builds, Latin subset only (Spanish, the peso and the symbols the screens
  use), 70 KB for both, SIL Open Font License 1.1 (the licence files sit next to them). They are preloaded and kept
  for offline use like the rest of the app (the worker keeps `.woff2` files and checks their hashes, #58). The
  design's tokens the screens use (colours, radius, layout sizes), focus outlines, thin scrollbars, aligned digits,
  reduced motion and lighter purples for text (the button purple is too dark to read on the dark surfaces) are in
  the Ui library's `budget.css`. The app was dark only until #212 (below).
  Each colour is written once: a token MudBlazor also has reads MudBlazor's variable, written from `BudgetTheme`,
  and only the design's own colours and the seven the page shows before the app starts (the loading screen, the
  new-version bar and the error bar of a failed start) have their value in `budget.css` (tests check those match the
  theme, that no other token repeats a theme colour, that every MudBlazor variable read exists, and that the pages'
  own styles, `host.css`, read only tokens that exist before the start). Two colours
  are a little lighter than the design's, for contrast: a field's outline (3:1) and placeholders (4.5:1). The
  overrides name MudBlazor's classes, so browser tests check them on the app's own screens after every MudBlazor update:
  the focus ring (buttons, links, panel headers, switches, radios), the lighter purples, the field colours and
  placeholders, and spinners under reduced motion. Tokens no screen uses by the end of #91 are removed then.
  Since #91's PR 4, `budget.css` has a "Screen pieces" section for the spec's shared components (screen header, month
  switcher, category dots, status tags and meters, stat and hero cards, banners, the composition bar and its series
  colours, `wide-only`; since PR 5 also chips, the segmented choice, the money field, `narrow-only` and
  `screen-wide`; since PR 6a the colour swatches; since PR 6b days of rows, a row's menu, the day chips, the form as a
  sheet on phones and a plain fieldset; since PR 7 the info banner and actions pinned on phones, `pinned-actions`;
  since PR 9 a tag, `tag` (grey, `primary` or `danger`), and a plain note, `info-banner neutral`),
  which any screen may use. By convention a screen's own rules carry its prefix
  (`overview-`, `breakdown-`, ...) so they don't reach another screen; each redesign PR prefixes its screen's older,
  generic class names. Nothing enforces the convention; since PR 8 every redesigned screen's own rules carry their
  prefix (Categorías': `tree-`, the category tree; «Mi perfil»'s and Familia's: `device-` and `family-`), so no
  screen's rules reach another's.
- **Amended 2026-12-31 (#212): a light theme, following the device.** The app is light or dark as the device is set and
  changes with it while open (a phone that turns light in the morning and dark at night), losing nothing being typed. The
  user chose the look from mock-ups: a pale green page, white cards, the same purple, and the main card dark green in
  both themes. Built in parts: the two palettes and following the device; then «Automático», «Claro» or «Oscuro» to
  choose, kept on each device; then the Android app's own parts.
  - Each colour is still written once, now as a pair: `BudgetTheme` has a light and a dark set of MudBlazor's colours, and
    `budget.css`'s own are `light-dark(light, dark)`, so they change without the app's code, before it starts too. The
    main card asks for the dark colours (`color-scheme: dark`), so what is on it needs no rules of its own; tokens that
    read MudBlazor's variables stay light there, so it doesn't use them. `light-dark()` needs a browser or
    Android WebView from 2024 on (Chromium 123, Safari 17.5, Firefox 120), with no fallback for older ones (the user's choice: every browser in the family is newer).
  - Categories' and members' colours were chosen for dark surfaces: the light theme draws a darker version of each
    (`Swatches`; the user's choice), 4.5:1 or more as a letter on its own tint. What is stored doesn't change, and a
    colour added to a palette needs its darker version (a test checks it). A colour's name is the stored one's in both
    themes, though the light theme's «Amarillo» is a brown and its «Limón» an olive (the user's choice).
  - **The choice** (part 2): «Automático» (the default), «Claro» or «Oscuro» under «Tu color» on «Mi perfil» (the
    user's choice of place). It is the device's, whoever is signed in: signing out keeps it. `theme.js`, in both pages'
    `<head>`, keeps it in localStorage and applies it before anything shows, the loading screen and the browser's own bar
    included; `ShownTheme` tells the screens, so MudBlazor's colours go with it. Where nothing can be stored it lasts
    until the page is reloaded. A tab already open takes a choice made in another when it is reloaded.
  - **The Android app's own parts** (part 3): its splash screen, the bars around the page and the page's colour while it
    loads go with the look chosen, `IDeviceTheme` in the screens' library, which Android answers with its own night mode
    for the app (`UiModeManager.setApplicationNightMode`). Android keeps it, so the splash screen has it before the app
    runs; `theme.js`'s choice stays the one that counts, told to Android at each start. Going back to «Automático» is
    Android's `MODE_NIGHT_AUTO`, which for one app means none of its own (its documentation is unclear; read in Android
    15's and 16's source, and tried on a phone).
  - The contrast tests cover both themes. The installed web app's manifest has room for one colour, so its start screen
    stays dark.
- **Amended 2027-01-01 (#224): easy math in the amount fields** (the user's request; the look chosen from mock-ups).
  - A sum typed in any amount field («45.000 + 12.500 × 2», `MoneySum`) shows its result under it («= $ 70.000»), which is
    the field's value all along: a form can be saved at once, and only the result is saved. A moment after the field is
    left the result takes the sum's place; leaving the whole app or window keeps the sum, to look a figure up in another
    (the user's choice).
  - A calculator at the field's end shows + − × ÷ as buttons, as phones' number keypads have none; they type at the
    caret. On a computer they can be typed («*», «/» and «-» too), so they are left out of the Tab order.
  - × and ÷ go before + and −. A result is rounded to the peso (the user's choice); an amount alone keeps its centavos. An
    operator still waiting for its amount, and a ÷ 0, don't count. An operator typed beside another takes its place, on
    either side of it (the user's choice). An amount deleted digit by digit leaves its place empty and both operators in
    place («45.000 + × 2»), to type another there; while empty, what it is multiplied or divided by doesn't count (the
    user's choice).
  - A result below 0 in a field without a sign stays as the sum, and can't be saved: the form's rule says why («Monto a
    repartir» too, the user's choice).
  - «Actualizar saldos» puts each account over its two amounts in windows under 1280px, so large ones fit beside the
    calculator.
- **Implemented (#91, PR 2): the shell.** No top app bar. On wide screens a sidebar: the brand, every screen in
  the same order as before (Familia for admins only), and who is signed in with "Cerrar sesión" beside the name (it
  asks first, as before). Under 860px (the design's breakpoint, in CSS, not MudBlazor's 960) bottom tabs instead:
  Inicio, Movimientos, "+", Presupuesto and "Más". "+" opens Movimientos with "Nuevo movimiento" open, on the month
  being looked at, so it is the same add flow as the screen's own button ("Agregar otro", the list filling in
  behind); with no rubro it opens nothing and the screen says why. "Más" is a sheet from the bottom (a MudDialog
  at the bottom: focus kept inside, Escape and the backdrop close it) with Ingresos, Categorías, Mis dispositivos (now «Mi perfil»),
  Familia, and who is signed in with "Cerrar sesión"; it looks current while on one of its screens. The current
  screen is marked for screen readers too (`aria-current`). Both navigations are always rendered and CSS shows one,
  so the hidden one is out of reach of the keyboard and screen readers. **One month for every month screen**
  (Inicio, Ingresos, Presupuesto, Movimientos): picking a month on one keeps it on the others, and each keeps it in
  its address (`?mes=2026-10`), so a reload or a link opens that month; the app starts on the current month. An
  address with a month no entry can have (before 2000, more than a year ahead) or that isn't a month is ignored and
  set right after the load. Until a month other than the current one is picked, the screens show the current month
  and follow the device's date (an app left open into a new month shows the new one, and "+" starts on today); a
  picked month stays until the app starts again or the current month is picked again. A screen left open past the end
  of a month catches up as soon as it is used again (its link, coming back to it, "Actualizar", the app coming back to
  the front, "+"); until then its arrows move from the month it shows. A failed load never pins an old month: only a
  picked month goes back to the month shown. A load that ends after its screen was left changes neither the month nor
  the next screen's address, and a left screen's arrows and saves change nothing. The four screens share this as
  `MonthScreen`. "+" is acted on once or not at all: when Movimientos' first load ends (the form opens, or the ask is
  dropped if nothing loaded), at once afterwards (it opens where the «Nuevo movimiento» button is enabled, and is dropped
  otherwise), and leaving the screen drops it. Lists load with placeholders in the shape of a list instead of
  a spinner.
  - **On a computer, Ctrl+Enter** does what "+" does (#135, `new-movement-key.js` and `NewMovementKey`): on wide
    screens only, from any signed-in screen, but not while typing in a field (a focused switch or checkbox isn't one),
    nor on a focused link (the browser's Ctrl+Enter opens it in a new tab: so too right after clicking the link of
    the screen already open, which leaves the focus on it), nor with another key held, nor over an open dialog or the
    budget editor (`BusyScreen`). With a modifier, as the accessibility rules ask of a shortcut (a single
    letter would need a way to turn it off, WCAG 2.1.4). The «Nuevo movimiento» buttons on Inicio and Movimientos say
    so: the browser's own hint («Nuevo movimiento (Ctrl+Enter)», no new layer on the page) and `aria-keyshortcuts`.
  - **Within the movement form, Ctrl+Enter saves it** (#162, `MovementDialog`), from any of its fields, as its
    filled-in button does: «Agregar» for a new movement (not «Agregar otro»), «Guardar» for an edit. Only when the form
    can be saved, with no other key held, not held down nor mid-composition (`CtrlEnter.Pressed`; `new-movement-key.js`
    tells the opening key's press the same way), and not while the rubro list is open (its own Enter picks from it); a
    second press while it is sending does nothing, as a second click, and a save that fails closes the list the same
    press may have opened. The merchant, the note and a typed date (in every form's date field, `DayChoice`)
    keep what is typed as it is typed, so the key saves the last of it; a date's error then shows while it is typed. The
    button says so as the others do («Agregar (Ctrl+Enter)», `aria-keyshortcuts`).
- **Implemented (#19, part 3): the pairing and sign-in screens.** Pairing until the device is paired, "Sin
  conexión" with a retry when the server couldn't be reached at startup (since #110 part 3a, only when the device
  remembers no member: one that does opens as them, D6), and the app bar's account menu with
  "Cerrar sesión" (since #91, beside the name at the foot of the sidebar, and in "Más" on a phone); how they follow D15's client rules is in D15 ("Implemented (#19, part 3)").
- **Implemented (#19, part 4): the family and device screens.** "Familia" (admins): members and their devices,
  adding a member, a new pairing code, deactivating a member and revoking a device (those two confirmed first;
  not yourself, not the device you're using), one action at a time; making a member an admin or not came with
  #62 (D15), also confirmed first. "Mis dispositivos" (everyone; «Mi perfil» since #212): «Tu color» (saved when picked, #91) and your own
  devices, read only. A new code is shown as a QR (QRCoder, a PNG image) and as text: the new phone scans it
  with its own camera app, which opens `/pair#CODE` (in Teddy when it is installed: D32, #122); the pairing screen fills in the code and the person still
  taps "Vincular", then lands on the home page. So the app needs no camera access (camera stays off). When the
  code expires the dialog says so instead of showing it, and it closes if the device signs out. A link opened
  on a device already signed in says so and takes the code off the address bar. Accepted: the browser's
  history (and the camera app's) can keep a code until it is used or expires, 10 minutes at most.
  Routes stay in English like the code (`/members`, `/devices`, `/pair`); only what the screen shows is Spanish.


- **Implemented (#21): Categorías, the category tree screen.** Everyone reads it, in the family's order: an
  expandable list, each category opening to its concepts and their rubros, with its opening balance in pesos
  ("Saldo inicial"). Admins add items (name, and a category's opening balance), edit them (renaming and moving are
  one edit: the dialog picks the new category or concept), move them up or down ("Subir" / "Bajar" in each item's
  menu, which sends the whole new order), archive them (confirmed first, saying what goes with them) and, with
  "Mostrar archivadas", restore them. The add/edit dialog sends the change itself: a refused name or balance is
  shown at that field, and a failure worth retrying above the buttons, with what was typed kept. The balance shows
  the amount as it will be saved ("Se guardará: $ 1.250,50"; Colombian format, so a dot is a thousands
  separator) and can't be saved when it breaks `Amounts`.
- **Amended 2026-12-23 (#108): the app is called Teddy, with its own icon.** On screen the app is **Teddy** (the
  user's choice): each screen's tab title («Inicio · Teddy», `ScreenTitle`, from `AppName`), the sidebar, the web app's manifest (its
  name when installed), and later the Android app's name. The database, the tokens' issuer and audience, the
  Android app's id, the container image's name and the domain keep their names. The code and the repository kept theirs
  until 2026-12-31 (#116): now `Teddy.*` (once `BudgetManager.*`) and `jhonathann/Teddy` (how the app's updates follow
  it is in D33). The admin tool also keeps its old path in the image, `/app/admin/BudgetManager.Admin`, a link to
  `Teddy.Admin`: the server's `compose.yaml` runs it by that path, for images from before the rename too, so a rollback
  still works.
  The icon is a gold coin with a budget pie stamped on it, one slice lifted out, on the brand green fading to the
  purple (the user's pick from a few drawn for this app; nothing taken from elsewhere). Its source is
  `Teddy.Ui/Branding/teddy.svg`, and `teddy-square.svg` is the same edge to edge, for systems that crop to
  their own shape. The PNGs are drawn from them (`docs/development.md`): the web app's install icons (192 and 512,
  and a maskable 512), its tab icon (48), Apple's (180), and the sidebar's (96, in the Ui library, so the Android app
  has it too). It replaces Blazor's default icon and the sidebar's pie.
- **Implemented (#127, part 1): one loading screen.** The screens around the main ones get the redesign's look (#91),
  from mockups the user picked from. While the app starts, both apps' pages show Teddy's icon in a ring with
  «Cargando» under it; only the ring is in the screen's flow, so it sits in the middle of the page, about where the
  Android app's splash shows its coin (the page sits between the phone's bars), and nothing written under it moves it
  (the user's pick of two). On a screen under about 270 px tall, the words under it run off the bottom. On the web the ring fills as the app downloads, with how much under «Cargando»; in the Android app,
  whose page can't tell, and in both while the device signs in (`StartLoading`, in place of MudBlazor's spinner),
  a part of it turns, as a spinner (`turning`). It keeps turning with reduced motion, as MudBlazor's spinners do: a stopped
  one looks stuck. Its styles are in `host.css`, shared by both pages (the web app's own `css/app.css`, which held
  only the old ring, is gone); its icon is a 256 px PNG drawn from `teddy.svg`, sharp on a phone's screen.
- **Implemented (#127, part 2): before signing in, a card.** «Vincular este dispositivo» is a card in the middle of the
  screen with Teddy's icon and name over it, the code shown in wide capitals (as Familia shows it; the server reads
  it in any case) and «Vincular» the card's width; on a phone the card is the screen itself, its icon larger and
  centred over the title. «Sin conexión» (`NoConnection`) is a short card of the same kind, its icon in a tile. Both
  keep room under the card for the new-version bar, as the screens do, and Familia's code dialog shares the code's
  spacing. What they say and do is as before.
- **Implemented (#127, part 3): the bars.** «Hay una versión nueva» is a dark card floating at the bottom (the user's
  pick of two, over the purple strip across the width): on a computer at the bottom right, on a phone across the
  bottom, clear of the tabs' «+» (near the edge while the keyboard is up, #139), with an icon and «Actualizar» a
  finger's size; the screens keep room under their content for the card and the gap under it, a message of up to
  three lines on a phone (longer ones, on the narrowest phones, can cover a little of the last row while they show),
  and a field brought into view stops above it, on a computer too. The web app's bar and the Android app's
  (`UpdateBar`, D33) look the same. The unexpected-error bar stays along the bottom edge, over everything, with an
  icon, «Volver a cargar» as a button and a real close button in place of a «🗙» character. When they show, what they
  say and what they do are as before; their layers too (`host.css`): the error bar over everything, the new-version
  bar over the page and the tabs, under menus and dialogs.
- **Implemented (#127, part 4): a list's states and «Página no encontrada».** A list with nothing to show says so under
  its screen's icon, in a dotted box (`EmptyState`); while it loads, its placeholders are rows in a row's shape (a
  tile, two lines, an amount); when it couldn't load, the error and «Reintentar» are one card in the soft red of the
  app's other notices (`LoadFailed`). «Página no encontrada» has an icon over it and «Volver al inicio» is a button,
  still a link (to `./`: the page's base, the app's home, where the sidebar's Inicio goes). What they say, and the
  screens' buttons, are as before.

## D29 — Keeping screens fresh: on open, on return, on request · Decided (2026-12-18)

The family's data changes slowly (a few entries a day) and the app has three users, so there is no polling and
no push (#63):

- A screen with shared data **loads it when it opens**, **again when the app comes back to the front** (its tab
  or the installed app becomes visible: `AppFocus`, from a small script, `focus.js`), and **when its refresh
  button is pressed**.
- **A change refused because the data changed meanwhile** (404, or a 409 not about a field the person typed)
  **reloads the screen and says so**: trying again as it was can't work.
- A reload that fails keeps what was shown and says so, rather than emptying the screen.
- After the offline outbox (D6) sends queued entries, the screens showing them reload (when the outbox exists).
- **Implemented (#21):** in `Ui/Shell`, so every screen does the same: `RefreshButton` ("Actualizar", which also
  reloads when the app returns; watching starts once, in `AuthGate`), `Changes` (one change at a time, the screen
  busy meanwhile, reloaded after, its result returned) and `Refusal` (what a refusal means and what follows: try
  again, reload, or stop; at the field it names). A request that gets no answer, or times out, is "try again".
- **Implemented (#67):** `Loads` holds a screen's data and the load rules: only the newest load's answer is shown,
  so a late, older one can't undo a newer screen; a failed first load offers "Reintentar" (the loading placeholders, a spinner before #91, while it
  retries); a failed reload keeps what was shown, with a warning. `Changes` hands a refusal about a field to the
  screen's own form (`atField`), and can run a step before its reload (`done`: a new pairing code shows at once).
  Categorías, Familia, «Mi perfil», Ingresos (#22), Presupuesto (#23), Movimientos (#25) and Inicio (#26) all follow it the same way: the `Loads` named after its data, one
  `ReloadAsync` for "Actualizar", "Reintentar" and `Changes`. In Categorías, "Mostrar archivadas" shows whether
  the tree on screen includes archived items.
- **Amended 2026-12-21 (#91):** the refresh button shows only on wide screens. On a phone the screens reload as
  above, when they open and when the app comes back to the front; pull-to-refresh may come later.
- **Implemented (#22, part 2):** a dialog that sends its own change uses `SendingDialog`: held open while it
  sends, and a refusal shown at its field, above its buttons, or by the page once it closes. The Spanish wording
  of the shared rules (`Domain/Refusals`) is in `RuleTexts`, built from their limits where those are values; an amount field's keyboard,
  "not a number" text and preview are in `AmountInput` (an empty number field is never called wrong, the form just
  can't be saved yet; only text that can't be read says so, in every form, Presupuesto's % included, #25), and a date field's format, window
  and errors in `DateInput`.

---

## D30 — Spreadsheet import: 2026 only, read locally, applied on the server · Decided (2026-12-19)

- **What (O8):** only 2026, January to November; December and everything after go into the app by hand (they also
  test every flow with real data). The sheet's opening balances for 2026 ("final balances of the previous year")
  already carry 2024 and 2025's result, so each category ends November with the carry-over it would have after
  importing all three years; older years' trees differ (renamed and moved rubros would each need mapping onto
  today's tree, D17's "history follows the current tree"). They can be imported later if a feature needs them
  (it moves the budget's start back, with January 2024's balances).
- **The file stays out of the repository:** it holds real names and amounts, so its name must end in
  `.import.json` (gitignored, and left out of the image's build), and the reader refuses a path inside a git
  repository or one where a file already exists.
- **How, in two steps (#27):** a local reader (`Teddy.Import`, a console project that never ships in the
  image) reads the exported workbook and writes the import request (`ImportRequest`, in Contracts: a wire format
  the two programs share) to a file outside the repository, with a report: what it noted (amounts rounded to the
  cent, formulas kept whole, summary names matched by position) and a check against the sheet's own summary tab
  (each category's spending and what it has left, every month, as the app will calculate it). The admin tool then
  applies the file on the server in one transaction (#27, part 2). The workbook, the file and the earners' names
  never enter the repository (D12); the spreadsheet library stays off the server.
- **Reading the sheet:** the tree from the month tabs (a category or concept on its first row only); one movement
  per amount, a cell like `=a+b-c` giving one per term with its sign, any other formula its saved result as one
  (noted), the day by column position from E up to the TOTAL column (the headers' dates are a template's); income
  from BUDGET, one entry per earner row (mapped to a member with `--earner "SALARIO A=<member>"`) and "OTROS
  INGRESOS" for the household, dated the 1st (the sheet has no day; a salary that adds a prima stays one entry,
  noted); each month's shares; opening balances from PPTO. MES. A category or concept with no rubros yet is kept,
  empty; an amount on a row with no rubro, or an income with no label, is an error. Names have runs of spaces and
  line breaks folded into one space (the reader's own rule, noted: the app refuses line breaks and keeps double
  spaces). Amounts beyond the cent are rounded as the app
  rounds money (half a cent up) and noted. Tree names compare as the app's database does (case ignored, accents
  count): two that clash are an error, and every month's movements take ENERO's spelling. Anything the app's rules
  refuse (a name with hidden characters, an amount too large, a cell that isn't a number or a formula
  whose result wasn't saved, an amount on a day the month doesn't have, a tree that differs between months) is an
  error, with the rule's own message, and nothing is written. The report is in English, like the admin tool (D28: only screens are Spanish).
- **Dependency:** `DocumentFormat.OpenXml` (Microsoft, MIT), in the reader only.
- **Implemented (#27, part 1):** the reader, tested on a made-up workbook with the real layout. On the family's
  workbook it finds no errors, and every figure matches the summary tab.
- **Applying it (#27, part 2):** `import --by "<member>" [--dry-run]` in the admin tool, with the file piped in
  (`docker compose run --rm -T admin import ... < x.import.json`: the container keeps no copy, and compose needs no
  change). `HistoryImport` (Infrastructure) checks the file first: every field the shape needs, and every value
  against the app's own rules, the first problem refused by where it is in the file (`movements[12].amount`). Then,
  in one transaction:
  - It refuses if anything is dated on or before the last month imported (income, movements or saved shares, even
    older ones: shares saved earlier would move the budget's start, and the opening balances with it). What comes
    after (December, entered by hand) stays as it is.
  - Earners and the member it's logged by must be active members, named exactly (as the app names members).
  - The tree is matched by name with the active items: one already there takes the sheet's opening balance (the
    output shows each change) and the file's items take the sheet's order, with any other active item after them, in
    its own order (`TreeArrangement`, Domain). Nothing is renamed or archived. Names compare with `TreeNames` (Domain,
    shared with the reader): case ignored, accents counting. On the server .NET runs without ICU, so a name written
    with a separate accent mark can look different to it and equal to the database; the database's unique index then
    refuses it, and the import says so plainly (it clashes with another name under the same parent, in the file or in
    the app: "rename one of them"), with nothing imported.
  - Income and movements are logged by that member, now, with no note, a microsecond apart so each screen lists a
    day's rows top-down as the sheet had them: income in the file's order (Ingresos listed the oldest first; since #91,
    PR 6b, it lists the newest first, so a day's imported income now reads bottom-up), movements in reverse
    (Movimientos lists the newest first). Movements are marked `import`.
  - It locks the tree, budget, income and movement tables against writes (and members against changes) while it runs,
    about a second, so what it checked still holds when it saves: the app's writes wait, reads go on. (A serializable
    transaction wouldn't do: PostgreSQL only checks serializable transactions against each other.) It waits at most
    5 seconds for each lock. That timeout, or a deadlock with an admin's edit at the same moment (the edit holds a
    category's row and waits for a table the import holds), is refused as "the app was busy, run it again", with
    nothing imported; the edit may fail once too (accepted: the import runs once).
  - `--dry-run` does all of it, prints the same summary, and rolls back.
  - The command reads at most 16 MB (a year is about 150 KB) and says first that it's reading standard input, so a
    wrong file piped in can't fill the server's memory and a forgotten `< file` isn't a silent wait.

  The admin tool's commands keep no audit log of their own (D15: running them takes server access); the printed
  summary is the record, and imported rows are marked as above.

## D31 — Browser tests: Playwright, Chromium, on every pull request · Decided (2026-12-20)

- **What they're for:** the little the app runs only in a browser, which bUnit fakes: `auth.js` (D15: one tab at a
  time signs in, the access token shared, signing out everywhere, the device cookie), `focus.js` (D29: a screen
  reloads when the app comes back to the front), `money.js` (#91: an amount field's caret kept while it tidies what
  is typed; #224: its operators typed at the caret), `outbox.js` (D6: the queue kept offline, shared by the tabs under one lock, a stuck tab given up on after
  10 seconds), `connection.js` (D6: the connection coming back sends it), `memory.js` (D6: what the device remembers
  between starts), `keyboard.js` (#143: the field typed in brought back into view when the window shrinks; #139: the page marked
  while the keyboard is up),
  `new-movement-key.js` (#135: Ctrl+Enter opens «Nuevo movimiento» on a computer), `theme.js` (#212: the look chosen on
  the device) and the
  published offline worker (#58).
  Screens stay tested with bUnit; a browser test isn't added for a
  flow bUnit and the API tests already cover.
- **How:** `tests/Teddy.Browser.Tests`, with Playwright for .NET (Microsoft, Apache-2.0) and xUnit. Each test
  opens a fresh browser profile whose tabs share cookies, Web Locks and broadcasts as a phone's browser does, and
  whose browser reports (console errors, failed requests) a failed test shows (`LoggedContext`). A test of the app
  (`BrowserTest`) starts the real API serving the real web app (`LiveApp`: Kestrel over HTTPS on a free local port,
  with a certificate made for the test, since the device cookie is always Secure) on its own throwaway database, and
  checks what the browser did in the database (the device kept or revoked, and why). The worker's tests serve the
  published worker on a small site of their own instead (`WorkerSite`: plain HTTP on 127.0.0.1, which a browser
  trusts for a service worker without a certificate, and a manifest of real hashes).
- **Covered:** pairing lands signed in, with the device cookie as D15 sets it (HttpOnly, Secure, SameSite=Strict,
  Path=/), and a reload stays signed in; a second tab signs in without revoking the device; two tabs signing in at
  once take turns (a sign-in is held until a second one asks, so without the lock they'd overlap; the server's
  record of a repeated sign-in stays empty); signing out in one tab signs out every tab, revokes the device and
  deletes the cookie; a device revoked elsewhere shows pairing in every tab once one of them asks the server (the
  others are told by it); coming back to a tab reloads the screen; and the published offline worker (#58), on a
  small site of its own with a manifest of real hashes: an altered cached file or page is fetched again and kept as
  published, offline the published files are served and an altered one isn't, a file the server no longer serves as
  published is refused, and a file that wasn't published is neither served from the cache nor kept; a published file
  stored with another status or type (a redirect, a script as text) is served as published, each kind of kept file
  with its own type and the proxy's headers (a WebAssembly module compiling as it downloads), the globalization data
  of other languages isn't kept, and opening a published file shows that file.
- **Not covered:** the app's own tests run it in Development, so its pages get the development service worker, which
  does nothing; the published one is tested on its own small site (above), not with the app (its passing `/api`
  requests straight through is not exercised).
- **One part is played by the test:** a headless browser never hides a tab (switching tabs or minimizing leaves
  every page "visible"), so the focus test reports the tab hidden and then visible, as a browser does; everything
  after that is the app's own.
- **Chromium only** (the engine of Chrome on Android and of Edge/Chrome on a PC), its headless build. WebKit (Safari)
  can be added if someone in the family uses an iPhone.
- **When:** in `build-and-test`, on every pull request, as part of `./scripts/coverage.sh`, which runs them apart,
  after the other tests, so nothing competes with the browser for the machine: run beside them, Chromium slowed
  bUnit's short waits past their limit (the user's choice, over longer waits). Without `BROWSER_TESTS=1` they are
  listed as skipped (`[BrowserFact]`) and nothing starts for them, not the browser nor their database; in their own
  run a skipped one fails, so they can't stop running unnoticed. Every test there is a `[BrowserFact]` (a test checks
  it); those of the app derive from `BrowserTest`. Their coverage joins the report (D19). CI installs the browser the Playwright
  package pins; on a developer machine it is installed once (docs/development.md). They add about half a minute to
  a minute.
- **bUnit waits up to 10 s** (`UiTestContext`), not its default 1 s: on a busy CI machine a screen test's wait for a
  render outran 1 s even with no browser running (2 of 4 runs; `main` had been lucky). A wait that passes still
  returns at once.
- **CI runs without Testcontainers' reaper** (Ryuk): its containers went away seconds after each test project's run,
  and a container removed while the browser tests run changes the runner's network, which makes Chromium drop their
  requests (`net::ERR_NETWORK_CHANGED`: 2 of 4 runs failed). The tests remove their own containers; the runner is
  thrown away. A developer machine keeps the reaper (Docker Desktop's network changes stay inside its VM).
- **Updates:** a Playwright update makes each developer machine download a new browser that nothing checks against
  a hash, so it is a developer tool for Dependabot: its release notes get a look before it is merged (D22).
- **Found on the way:** the account menu's button had no accessible name (the label was on its wrapper, not the
  button), so a screen reader announced an unnamed button; fixed, and its bUnit test now looks for the button.

## D32 — The Android app: MAUI Blazor Hybrid, its own project and CI job · Decided (2026-12-24)

The Android app of D5 (#108): the shared screens in a WebView, as a .NET MAUI Blazor Hybrid app.

- **The project:** `src/Teddy.Mobile`, which references the screens only (`Teddy.Ui`; the architecture
  tests check it: the app reaches the data through the API, as the web app does, D25). Its namespace isn't
  `Teddy.Android`: that would hide Android's own namespaces (`Android.App`, ...) inside it. Its platform files
  keep the app's namespace, as MAUI's template does (its `.editorconfig` lifts IDE0130 there).
  - It isn't in `Teddy.slnx`. Building it needs MAUI's Android workload, so the solution, the coverage gate
    and every other project still build without it (on a machine with no Android tools too).
  - CI builds it in its own job, `android`, with the release's own command (an APK in Release, D33, without the
    release key), set up as the release is (`.github/actions/android-setup`: the workload and whatever Android pieces
    it needs beyond the runner's SDK), and checks its format. Not a required check yet.
  - Its stylesheets are the web app's: `budget.css` and `host.css` (the loading screen and the error and new-version
    bars, #127), both in the screens' library. Its page has a Content Security Policy
    of its own files only (no remote script, style, font or connection: the requests go through .NET, below).
- **What the phone shows and keeps:** the name **Teddy** (D28), the id `com.jhonathann.budget` (an update must keep it:
  a different id is a different app), Android 15 at least (API 35: every family phone runs it, the user's choice).
  Its icon is Teddy's, as Android's adaptive icon: the gradient behind and the coin in front
  (`Branding/teddy_background.svg` and `teddy_foreground.svg`, drawn from `teddy.svg`), so each launcher crops it to its
  own shape (a round one shows only the coin); the splash screen is the coin on the page colour, light or dark (D28). Where the
  system tints every icon in one colour (themed icons; one of the family's devices does), it uses a silhouette of its
  own, the coin's rim with its pie inside (#208, the user's choice): MAUI's own icon has the whole coin there, which
  tinted is a solid disc. So the manifest names the app's own icon (`Resources/mipmap-anydpi/teddy.xml`), made of the two
  images MAUI draws and that silhouette.
- **Signing in** (D15): `AddAppSession<KeystoreTokenStore>()`, so `AppTransport` (#108, part 2) with the device token in
  `KeystoreTokenStore` (`Mobile/Auth`; its work runs off the screen's thread). Not MAUI's `SecureStorage`: it saves with
  Android's `SharedPreferences.apply()`, which returns before the write is on disk, and `IDeviceTokenStore` needs a
  save that is. The token is in the app's private files, encrypted (AES-GCM) with a key the Android Keystore
  keeps and never lets out, so the file alone is no use. Each save is durable when it returns, as `IDeviceTokenStore`
  asks: the new file is written and flushed, renamed over the old one (one or the other, never half), and the folder
  flushed too. The app has no backup (`allowBackup="false"`) and nothing of it goes to a cloud backup or a new phone
  (`dataExtractionRules`): a copy of the token never reaches another phone, and a restore never brings back one the
  server has retired.
  - **The outbox** (D6, #110 part 2): `AddAppOutbox<FileOutboxStore>()`, one file next to the token's, written the
    same durable way (`DurableFile`), not encrypted (D6 says why), and kept out of backups by the same rules.
  - **The captured notifications** (D7, #111): `AddAppCapture<AndroidCaptureDevice, FileCaptureStore>()`, the
    listener (`BankNotificationListener`, bound only by Android) and one file next to the outbox, written through the
    same `DurableTextFile` and kept out of backups the same way; not encrypted, as the outbox. A debug build («Teddy
    dev») can be read over USB, so it holds only made-up notifications (D7).
  - The store never makes a key to read with: a token it can't decrypt is reported as a failure (pairing is shown,
    the file kept, D15). Two keys take turns, and the file starts with the one that sealed it: a key Android refuses
    when saving (for good, or a passing fault) is left for the other, made anew, and deleted only once the new file is
    in place. So no failure on the way loses the token the old file holds, which is still current (D15).
- **«Nuevo movimiento» from the home screen** (#126): a 1×1 round + widget (`NewMovementWidget`) and a long-press
  shortcut on Teddy's icon (`shortcuts.xml`), the user's choices, open Teddy on the form. Android can't put the form's
  fields in a widget, so both only open the app: the activity hands the request to the screens (`NewMovementLaunch`),
  which take it once signed in (from memory too, offline: D6; `NewMovementFromOutside`) and then do what the + button
  does. A request never takes a busy screen away (`BusyScreen`): an open dialog (a second form over a first could save
  a movement twice, and leaving a screen closes its dialogs) or the budget editor; what is open stays, and the request
  is dropped. Leaving Teddy drops a request not acted on yet, Movimientos still loading too, so the form never opens
  later out of nowhere. Back closes Teddy's window while the app lives on, and MAUI doesn't dispose a closed window's
  screens by itself, so they went on acting unseen (#142): a destroyed window's web view is disconnected (`App`), which
  disposes its screens in the background (MAUI 10's default; its blocking disposal was the reason not to at first).
  A new window also makes the request forget earlier screens (`NewMovementLaunch.ForgetScreens`), for the time before
  a closed window's disposal ends (Android may destroy it after the new one starts), and only the newest window drops
  a request when stopped (Android may stop a closed one late). Opened by the widget from scratch (its process gone,
  e.g. Teddy swiped away from Recents), the window starts on Movimientos (#142). The form was closed there: until the
  address first changes after the app starts, MudBlazor takes any change for leaving the page and closes the dialogs,
  so the screen writing its month in the address, a moment after the form opened in the web view, closed it. So the
  app's dialogs close only when the page's path changes (D28, "Dialogs"). Back abandons a change still being sent (a delete, an
  edit), as closing a browser tab does; a new movement is kept and sent again (D6). The activity is single-top, so the widget reaches the app already open rather than a second
  one. Android opens a static shortcut by clearing its task, which would restart Teddy's screens, so the shortcut opens
  an invisible relay in a task of its own (`NewMovementRelayActivity`) that asks as the widget does. Their names are
  fixed, since the shortcut and widgets placed on a home screen name them (the activity's is the one .NET gave it
  before, so the icon already on the home screen still opens it); the widget and the relay aren't exported (Android
  and the launcher reach them anyway).
- **«Teddy dev»** (#147, to try fixes such as #142 on a phone): a Debug build is a separate app
  (`com.jhonathann.budget.dev`, named «Teddy dev»), so a change can be tried on a family phone, in the real web view,
  without replacing Teddy or its sign-in; it is paired as another device. A debug build can be inspected over USB while
  installed (the user's accepted trade-off), so it is kept only while trying a change: then revoked and uninstalled,
  with USB debugging off. It has no updates (a release would replace Teddy, not it), and names what
  must be unique on the phone after its own id (the update files' share). Releases are built in Release only (D33).
- **The pairing QR** points at the site (`SiteAddress`, the API's address), not at the page showing it: in the app
  that page is the WebView's own address, which no other phone can open.
  - **Scanned on a phone with Teddy, it opens Teddy** (#122, an Android App Link; without Teddy, the browser as before):
    the app asks for `https://budget.jhonathann.com/pair` and nothing else, and Android gives it the link only once the
    site says it may, in `/.well-known/assetlinks.json` (the API writes it: Teddy's id and its release key's
    certificate, both public; a test checks they are the releases'). So «Teddy dev» doesn't get the links, and changing
    the release key changes that file too.
  - An invisible activity (`PairingLinkActivity`) hands the link to Teddy, as the icon's shortcut does, and the screens
    take its code (`PairingLaunch`): «Vincular este dispositivo» fills it in and the person still taps «Vincular». On a
    phone already paired a message says so and the screen stays (the user's choice: leaving it would lose what is
    typed there). The code is
    never in the page's address, and leaving Teddy before a screen takes it drops it. The activity is open to other
    apps, as any link's must be: the most one can do is fill in a code, or show
    that message.
  - A phone with Teddy always opens the QR in it: to pair that phone's browser, the code is typed there.
- **The API** is `https://budget.jhonathann.com/`, as the web app's, always over HTTPS (the device token travels in the
  request's body). The app's requests come from .NET, not from the WebView, so no CORS rule is needed.
- **QRCoder's unused dependency** (`System.Drawing.Common`) stays out of the app (`ExcludeAssets="all"`): its
  Windows-only parts break Android's ahead-of-time compile, and the pairing QR (`PngByteQRCode`) doesn't use it.
- **MAUI is pinned and updated by hand**, three things together: the SDK (`src/Teddy.Mobile/global.json`,
  10.0.405), its workload set (10.0.405.2, the same file's `workloadVersion`) and the packages
  (`Directory.Packages.props`, 10.0.110, D16: .NET 10). A newer SDK brings a newer workload, whose MAUI the packages
  must match. `dotnet` reads the `global.json` of the folder it runs in, so the app is built from its folder (CI's
  job too), and its project stops a build on any other SDK. Dependabot opens a PR for each .NET 10 SDK patch
  (`dotnet-sdk`: the app carries the runtime its SDK builds, so this is how its security fixes arrive) and groups
  the MAUI packages (`maui`, no majors); these PRs are reminders, not merged as is (CLAUDE.md): the update is one PR
  with all three, after the workload is updated on the developer's machine (`dotnet workload install`, as an
  administrator on Windows) and the app tried on a phone.
- **Tried on the phone, not in the coverage gate:** the app's own code (its start-up, the page, the Keystore store) runs
  only on Android. It isn't in the solution, so the gate doesn't measure it; it is marked `[ExcludeFromCodeCoverage]`
  anyway, with the reason, so moving it into a measured project can't pass unnoticed. What it relies on (the screens,
  the session, AppTransport's rules for a store that fails) is tested in Teddy.Ui.Tests.
- **Installing it:** the family installs the releases (D33). A build from the developer's machine, by USB
  (`docs/development.md`, USB debugging off again afterwards), is for trying changes: a Debug one is «Teddy dev», next
  to Teddy (below); a Release one is signed with the machine's debug key, and Android installs an update only over the
  same key, so a phone with it uninstalls it (and pairs again) before taking a release.
- **The page keeps clear of the system bars** and the keyboard (`SafeAreaEdges.All`): since Android 15 an app draws
  under them unless it says otherwise, and the screens' own top would sit under the clock. For the keyboard, MAUI does
  so only when the window resizes for it rather than panning (#136): `App` asks for it (MAUI's own setting, applied when
  the window starts, over the activity's attribute, which only covers the moment before). Panning, as before, only moved
  the focused field into view, so the keyboard hid «Agregar» while typing the amount. With the page resized, a form (a
  sheet on phones) sits above the keyboard, its fields scrolling and its buttons in view (D28: the page's side). The
  app's page also asks for it (`interactive-widget=resizes-content`, as the web app's): both pages alike.

## D33 — Android releases: a version tag publishes the signed APK, and the app updates itself · Decided (2026-12-24)

D11's release and D13's update for the Android app (#109).

- **A release** is a `vX.Y.Z` tag on one of `main`'s merges (its first-parent line, so not a commit a pull request had
  along the way): the **Release** workflow builds the APK in Release, signed with the release key, with that version
  (Android's version code is X·10000 + Y·100 + Z, at least 1, so minor and patch stay under 100), checks the signature
  is the release key's (its certificate is in the workflow), and publishes it as a GitHub release, `teddy-X.Y.Z.apk`,
  with its SHA-256, marked as the newest only if it is the highest version (one release runs at a time). The
  repository is public, so its releases are too: the APK holds no secret, and without a pairing code it signs nobody
  in (D15). The tag form and the APK's name are what every installed app looks for (`ReleaseContractTests`).
- **Who can release:** the release key would let anyone sign an update every phone accepts, so the repository keeps
  release tags and the key's use to the owner: only the owner can create, move or delete a `v*` tag, the job that uses
  the key waits for the owner's approval, a change under `.github/` (what the release runs) reaches `main` only with the
  owner's review of its last push (`CODEOWNERS`; approvals reset when new commits are pushed), and a published release
  can't be changed afterwards (immutable releases; a fix is the next patch version). Others with write access can
  still publish a release of their own; the app's check refuses its APK (below), so the most it can do is hold
  updates back until the owner's next release.
- **The key meets as little code as possible:** the release builds the APK without it, as CI does (every project, build
  file and package runs there), and a second job, which never checks the repository out, signs it with the runner's own
  `apksigner` and the key, checks the signature verifies and is the release key's alone (its certificate is in the
  workflow; the log shows the ones found), and publishes.
- **The release key** is made once, outside the repository (PKCS12, RSA 4096, alias `teddy`), and kept in two places
  only: the secrets of the `android-release` environment, and the owner's own backup. Losing it means no update can
  ever be installed (every phone reinstalls and pairs again), so the backup is part of the decision
  (`docs/deployment.md`, "Android releases").
- **The app offers updates itself** (D13): once per start it asks GitHub's API for the newest release (`/releases/latest`,
  no drafts or pre-releases; no token, well within GitHub's limit for one family), and if it is newer than the
  installed version, «Hay una versión nueva (X.Y.Z)» with «Actualizar». It only takes this repository's own downloads,
  checked once the link is parsed: `jhonathann/Teddy`, exactly (the check tells capitals apart). The repository was
  `jhonathann/BudgetManager` until 2026-12-31 (#116), renamed once every device had a version that takes downloads
  under both names (0.1.9 and 0.1.10: they ask under the old name, and GitHub sends them on). A device with 0.1.8 or
  earlier is no longer offered updates, with no error: it needs a newer APK installed by hand once. No other
  repository ever takes the old name: GitHub would stop sending those versions on. «Actualizar» downloads the APK into
  the app's cache (refused past 200 MB, or when nothing arrives for 30 seconds, however the network stream behaves), and the app checks it is Teddy (the same id),
  signed with the installed one's key (or a key that key rotated to, as Android accepts), and newer, before it opens
  Android's installer, which asks to confirm: Android's own same-key rule covers only an APK with Teddy's id, so a
  lookalike under another id would otherwise install as a new app. The first time it asks the phone's «install unknown
  apps» permission for Teddy (`REQUEST_INSTALL_PACKAGES`). A failed check offers nothing (the next start asks again); a
  failed download says so and can be tried again, and a refused one says «No se pudo instalar: no coincide con la app
  instalada» (also what a phone with a build from the developer's machine sees, D32).
- **The bar is outside the sign-in:** the app mounts it on its own, next to the screens, so a phone that can't sign in
  (pairing, «Sin conexión») is offered the version that fixes it too, and nothing the screens do interrupts a
  download.
- **Where the code is:** the check, the download and the bar are the screens' (`Ui/Updates`: `Releases`, `UpdateBar`,
  tested in Teddy.Ui.Tests); the app gives only what Android does (`IAppInstaller`: its version, the
  permission, the file, the check of the APK, and handing it to the installer through its own FileProvider, which
  shares that one folder read-only). The web app has no installer and doesn't mount the bar: its service worker
  updates it (D28); `host.css` styles both bars.
- Not chosen: Obtainium (one more app on each phone), the browser downloading it (one more step each time).

## D34 — «Resumen»: the dashboards, starting with the year view · Decided (2026-12-26)

Phase 3's first dashboard (#153), designed with the user from mock-ups that stay outside the repository (made-up data,
D12).

- **One section for every dashboard:** «Resumen», one item in the sidebar (after Presupuesto) and under «Más» on the
  phone, whose bottom tabs are full. Dashboards are tabs inside it, so a new one adds no menu item. The first is
  «Año»: one year at a time, with a year picker over the years from the budget's start (D14) to the current one.
- **What «Año» shows** (design C of the mock-ups):
  - summary cards: spent in the year, the average per month, the highest month, and saved in the year (with its share
    of income and of its target);
  - «Gasto por mes»: a stacked bar per month by category, with the average line;
  - «Ingresos, gasto y ahorro»: each month's income, spending and saving, with the share of income saved;
  - «Presupuesto frente a lo gastado»: each category's plan against what it spent, and in how many months it went
    over (a savings category: in how many it met its target);
  - «Los rubros que más se llevaron»: the year's top 8 rubros by what they spent, with their share of spending;
  - «Por categoría»: a heat map, categories × months, with total, average and share of spending; a row opens onto its
    rubros.
- **The numbers** (rules in Domain, so mutation testing covers them):
  - **Spent** is what the overview counts (net of refunds, by each rubro's current place in the tree, D14), month by
    month. **Savings** (`kind = savings`, D17) is never spending: it shows as «Ahorrado» and has no share of spending
    («—»). Funds count as spending, since their money is spent.
  - **Closed months only for averages and plans:** the month in progress shows, marked «en curso», but the averages
    and budget vs actual count only the months already over (in October, January to September), and only from the
    budget's start. A year that has ended counts all its months from the start. Shares of spending are of the whole
    year, the month in progress included.
  - **A month's plan** is its target (that month's income × the share in force, as the overview's), without the
    money carried from before: adding up what each month brought would count the same leftovers again. Whether a
    category went over follows what it had left, carried on, as Inicio's cards do (amended 2026-12-26, #153 part 4: a
    fund is spent from what it built up, so judging each month alone would call that «Excedido»): a month is over when
    it ended short, and a category when its last closed month did. So that the bar says the same (amended 2026-12-27,
    #164: a fund spending its savings showed a long bar reading «Dentro»), a «Del mes» or fund category's bar measures
    what it spent against what it had over the closed months: what it brought into the first of them plus its targets
    since (what was left at the last plus what it spent: no leftover counted twice), as Inicio's «Disponible». A
    savings month with a target meets it as Inicio's «Meta cumplida» says (less than half a peso missing).
  - **The savings rate** is what was saved over what came in (income entries, D14), per month and for the year.
- **How it reads:**
  - The tables and charts show short amounts (amended 2026-12-26, #153 part 4: thousands such as «8.412» read
    oddly): from a million up in millones with two decimals («8,41 M»), from a thousand in mil («412 mil»), less in
    pesos (`Formats.Compact`); hovering shows the full figure. The cards, and the phone's list (a phone has no hover,
    #153 part 5), show whole pesos.
  - A figure or a bar segment opens Movimientos on that month with that category's filter.
  - On a phone the sections stack, the table becomes a list of categories that open onto their months (each opening its
    movements) and their rubros, and the top rubros show 5 with «Ver los 8».
- **Charts:** drawn in the app's own markup (amended 2026-12-26, #153 part 3: MudBlazor's charts report which series
  a click is on but not which month, so a bar segment couldn't open its month's movements). The same figures and links
  are in the table (on a phone, in the list's opened categories, #153 part 5), which is what the keyboard and screen
  readers use: a chart says what it shows in a sentence (the
  income chart, each month's figures, as the table has no income), and its bars are hidden from them and out of the
  tab order.
- **The API:** one read for the year (`GET /api/summary/{year}`, #153 part 1), calculated on each read as the overview
  is: per month the income, each category's target, spending and what it had left at the month's end (carried on from
  the budget's start, D14, as Inicio's), and each concept's and rubro's spending. It sends the figures
  month by month; the screens work out the totals, averages and plans from them, with Domain code (so mutation testing
  covers those rules too), and "the month in progress" is the device's month, as Inicio's is.
- **Implemented (#153, part 1): the year's figures.** Everyone signed in reads `GET /api/summary/2026` (a year from 2000
  to a year from now, else a 400 at `year`): the year, when the budget starts, each month's income, and per category
  (the active ones in the family's order, then the archived ones, each listed when it had a share in force or
  movements in the year: `BudgetYears.Listed`) its colour and kind, each month's target and spending, and its concepts
  and rubros with movements in the year (archived ones too, marked, so look-alike names can be told apart), each with
  what it spent each month. Spending before the budget starts counts, with no target. One snapshot, one query per kind
  of row, shared with the monthly view (`BudgetTree`: the listing order and where a category was spent; and the
  income and spending queries by month).
- **Implemented (#153, part 2): «Resumen» and its «Año» tab.** «Resumen» is in the sidebar after Presupuesto (under
  «Más» on the phone), at `summary`, the year in the address (`?anio=2026`; the device's year when it is missing or
  isn't one entries may have, `Dates.IsValidYear`, the API's rule too). The arrows go from the budget's first year to
  this one and replace the address (Back leaves «Resumen»), and the heading names the year on screen: while another
  loads, or when it fails to (then the address goes back to it too), as the month screens do; once «Resumen» is left,
  what it was still loading changes nothing. The tab shows:
  - the year in figures: spent (savings left out); the average per month over the closed months, or «—» with when the
    budget starts (if it starts after the year's first month) or «Aún no hay meses cerrados»; the highest of them with
    how far above the average it was (none when no closed month spent anything); and what was saved with its share of
    what came in (when there is a savings category; its share of its target comes with budget vs actual, part 4);
  - «Por categoría»: categories × months in millones or mil, the month in progress marked, each with its total, average and
    share of spending (savings has none, «—»), and a total per month for spending. A category opens onto its concepts,
    each followed by its rubros (archived ones marked); each level's shares add up to 100 % (`WholePercents`: «< 1 %»,
    «> 99 %») over what each row spent net, and a row that spent nothing net (or got more back) has none, «—»
    (`YearFigures.CountedSpending`). A figure links to that month's movements of its category (Movimientos filters by category, so a concept's
    or rubro's hint says so) and gives the full amount as the browser's own hint. Its tint is the category's colour,
    at most 35 %, so the text stays above 4.5:1.
  The rules are Domain's (`YearFigures`: what is spending, the closed months, averages, the highest month, shares); the
  screen's figures are worked out in `YearView`, the screen only formats them. Budget vs actual and the top rubros come in
  part 4, the phone layout in part 5.
- **Implemented (#153, part 3): the charts.** The tab (`YearTab`) shows, between the cards and the table:
  - «Gasto por mes» (`YearSpendingChart`): a stacked bar per month, one segment per spending category that spent
    (`YearFigures.CountedSpending`: a category that got money back that month has none), as tall as what they add up to
    against the busiest month's; the month's total above it, net of refunds as everywhere; the month in progress
    fainter (its bars only, so the label keeps its contrast); the average over the closed months a dashed line, its
    value in the note. A segment opens that month's movements of its category; its hint says the full amount and its
    share of the bar (a month's segments add up to 100 %). Accepted: when a category gets back more than it spent in a
    month (rare), that bar is taller than its net label and the average line.
  - «Ingresos, gasto y ahorro» (`YearFlowChart`): each month's income, spending and saving side by side, against the
    year's largest, each bar's full amount in its hint, and under each month the share of what came in that was saved
    («—» without income); above it, the year's share saved. For screen readers its sentence says each month's figures,
    which the table hasn't got (income, saving). Shown when there is a bar to draw.
- **Implemented (#153, part 4): budget vs actual and the top rubros.** Side by side, after the charts:
  - «Presupuesto frente a lo gastado» (`YearPlans`), over the closed months: each category with a plan or spending then,
    or that ended them short, in the table's order, what it spent against what it had (a savings one: its target). A «Del
    mes» or fund category reads «Excedido» when its last closed month ended short by half a peso or more, what it had
    left carried on (`YearFigures.Measure`, Inicio's `CategoryStatuses.IsShort`; the API sends each month's balance,
    worked out as Inicio's, `CarriedBalances`), else «Dentro»,
    with in how many months it ended short (`MonthsShort`). Its bar and amounts are what it spent against what it had,
    carried in included (`YearFigures.Measure`, which decides the verdict too; amended by #164, before which they were against the plan alone and
    could disagree with the verdict): «$ X de $ Y disponibles», the bar past the mark exactly when it reads «Excedido».
    With no budget ever saved nothing was carried, so nothing was available («Sin presupuesto»). One within whose
    targets only covered what it came in short has an empty bar, «$ 0 de $ 0 disponibles», as Inicio's, and so has one
    that only got money back; what it had shows as it is, below 0 too («de -$ 700.000 disponibles»). Accepted: at
    the half-peso edge an «Excedido» row can read «$ 100.000 de $ 100.000 disponibles», Inicio's rounding of each
    amount (its bar is past the mark).
    A savings one says how much of its target it put away, rounded as Inicio's
    cards (100 % only when met; none when it took out more than it put away), and in how many of its months with a
    target it met it (`MonthsMet`, `MonthsWithTarget`, `CategoryStatuses.GoalMet`). A «Del mes» or fund one with no plan
    reads «Dentro» when it carried money in, «Excedido» when it ended short (its bar full when it had nothing to spend),
    else «Sin presupuesto», with what it spent and no bar; a savings one without a target reads «Sin meta». The bar goes
    up to a quarter over, the mark at what it had (a savings one's, its target). Archived ones are marked. Shown once a
    month has closed.
  - «Los rubros que más se llevaron» (`YearTopRubros`): the year's 8 spending rubros that spent the most
    (`YearFigures.Top`, ties in the table's order), each with its concept (archived ones marked), what it spent, its
    share of spending (the table's) and a bar against the first.
  - The «Ahorrado» card adds its share of the savings target, over the closed months, «… de su meta hasta noviembre»:
    what the savings categories with a target put away, of their targets, rounded as Inicio's.
- **Implemented (#153, part 5): «Resumen» on a phone.** Under 860px (the shell's breakpoint) the sections stack, and:
  - «Por categoría» is a list instead of the table, in whole pesos (a phone has no hover to show the full figure): each
    category with its year's total, its share («84 % del gasto», under it) and average per month. Opened, it shows its
    twelve months, each a link to that month's movements of it as the table's figures are (a month that spent nothing,
    «—», opens nothing), then its concepts and rubros with their totals and shares. The same categories are open in
    both. Its buttons and months are 44px tall.
  - «Los rubros que más se llevaron» shows the first 5, and «Ver los 8» (the count it has) the rest, «Ver menos» back.
  - The charts leave out the figures over and under each month: twelve can't fit side by side on a phone. The list
    has each category's months, the year's share saved stays in the income chart's subtitle; a bar segment still opens
    its movements, but the note points to the list, whose months are big enough to tap.
- **Not now:** comparing years waits for a second year of data (the import brought 2026 only, D30); per-member views
  and longer trends are later tabs.

## D35 — «Patrimonio»: what the family has, and what its investments earn · Decided (2026-12-28)

Phase 4, designed with the user from mock-ups that stay outside the repository (made-up data, D12). It replaces the
sheets' net-worth tab, the monthly savings snapshots and the investments workbook (current-system.md).

- **One section, two tabs:** «Patrimonio», one item in the sidebar (under «Más» on the phone).
  - **«Resumen»** (the net-worth statement): net worth (what the family has − what it owes) with its change this
    month and this year, a chart of it month by month, what it is made of, and every account grouped by what it is
    (available money, savings and funds, investments, pensions, assets, debts).
  - **«Inversiones»** (the tracker): every account whose return is followed, by group, with what was put in, its
    value, its gain and its XIRR; a chart of value against what was put in; each account's own page with its records
    and its own chart.
  - Each chart shows a month's figures on hover or keyboard focus (as «Resumen»'s, D34).
  - **«Metas»** (money earmarked by purpose, an emergency fund of N months of spending, a planned purchase)
    isn't built (2026-12-31, #184; the user's choice): the app already covers what the family wanted, and the fund
    categories what builds up for a purpose. If it is missed one day, start with how many months of spending the savings
    cover.
- **One account per thing the family keeps, at its finest level** (each portfolio of a provider is an account), entered
  once: both tabs read the same accounts and the same records.
  - Each account has a **kind**, how the family uses it rather than what it technically is: a pension fund used as
    an investment is an investment. The kinds are the data model's (D17: bank, card, cash, investment, pension) plus
    a savings fund, an asset (a property, a vehicle: a value the family sets) and a debt (a loan: what is owed).
  - A **group** (its institution or provider) gathers accounts: «Resumen» shows a group as one line that opens to its
    accounts; «Inversiones» shows each account and the group's total.
  - An **owner** (a member, or the family) and a mark that **its return is followed**, which puts it in «Inversiones»
    whatever its kind.
  - Several funds paid with one payment and split by the provider are one account (the user's choice): the account is
    what the family manages.
- **Records:** every account keeps its value on a date; one whose return is followed also keeps what was put in or
  taken out (+ in, − out). One record, on screen and stored (`account_entries`, one row per account a day; #178, the
  user's choice: one table rather than values and cash flows apart): the date, the value before the contribution, the
  contribution (or withdrawal) and the value after (calculated). A record with no
  contribution only notes the value; when the provider doesn't show a contribution yet, the value before plus it
  stands until the next record corrects it, as the sheet does by hand. An asset keeps only its value; a debt keeps
  what is owed, which counts against net worth.
- **The numbers** (rules in Domain, so mutation testing covers them; calculated, never stored, data-model principle 2):
  - what was put in = Σ contributions − Σ withdrawals, an account's opening value (its first record's value before)
    counting as put in that day (the user's choice: an account first noted with money in it, or history that starts
    midway); gain = the latest value − what was put in;
  - **XIRR** (money-weighted): the yearly rate at which every contribution (out of pocket), every withdrawal (back) and
    the latest value (as if taken out that day) add up to nothing; for a group and for everything together, the same
    with all their accounts' flows pooled, never an average of their rates (the sheet's portfolio figure was a
    value-weighted average; the user's choice: the exact one, checked against the sheet once the history is in);
  - XIRR over the last 6 months, and over the last 12 (#204): the same, each account starting from its value on its
    latest record on or before 6 (or 12) months before the latest record of any account (an account younger than that,
    from its first record); «—» when no account goes back that far (it would repeat the rate since the start);
  - the volatility (#227), how much an account goes up and down: the standard deviation of its changes from a month to
    the next, without the contributions, as a yearly figure. Each change counts for the days it took (for monthly
    records it is about the changes' standard deviation × √12), and records under 20 days apart count as one. Since the
    start, and over the last 12 months; nothing is shown without a year with money in the account (and for the last 12
    months, money at their start, as the XIRR: the user's choice), with fewer than 8 changes, or above 1,000,000%. For
    several accounts, what their money did together, never an average;
  - a record's change (#204): its value before the contribution − the value the record before left, and that as a share
    of the latter; «—» for the first record;
  - the XIRR shows once the money has been in 30 days (the user's choice: over a few days a small gain is a huge yearly
    rate), counting only days with money: from the first day money went in to the last day any account still held
    money, so an account noted once or at nothing, or a nothing noted after all was taken out, stretches nothing; for
    the last 6 or 12 months, an account counts as going back that far only with money in it then; −100% when money went in
    and nothing came back; «—»
    when there is no single rate (none, or two that both fit; the user's choice) or it lies beyond −99.99% to
    1,000,000% a year. A day's flows count together;
  - net worth = Σ the latest value of every account (after that day's contribution) − Σ what is owed.
- **Implemented (#177): the numbers.** `Returns` (`Of`, `Pooled`, `RecentXirr`) and `NetWorth` in Domain's `Wealth/`,
  from `AccountRecord`s (a date, the value before, the contribution). The XIRR is found by bisection, actual days / 365
  as a spreadsheet's XIRR, to six decimals; the search always ends (it stops once its middle can't move). A card counts
  as owed; the debt kind joins with #178.
- **Implemented (#178, part 1): the records and the reads.** The kinds savings, asset and debt (a debt counts as owed);
  an account's `follows_return` and `fixed_monthly_contribution`; `account_entries`. `GET /api/wealth` (every account,
  archived ones too, with its latest value and, when followed, its figures; the followed accounts by group, accounts
  whose institution differs only in capitals being one group, and all together; net worth) and
  `GET /api/wealth/accounts/{id}` (one account with its records), for everyone signed in. Archived accounts count: what
  they hold and earned stays the family's. The grouping rule is Domain's (`Institutions`), and each group lists its
  accounts, so the screens nest them without it. The groups go by name letter by letter (the user's choice: the server
  runs without language data, so an accented first letter sorts after Z).
- **Rules for the accounts' editing (#178, the user's choices):** only an account the family has can have its return
  followed or a fixed monthly contribution, never a debt or a card (it would count as money invested, and a loan's
  payment isn't savings; the history import will check it too); an account is archived only once its latest value is 0
  (archived accounts leave «Actualizar saldos», so a value left in one would stay in net worth for good); and names are
  unique among the active accounts of one institution, capitals ignored (several providers may each have a
  «Portafolio 1»).
- **Implemented (#178, part 2): the accounts' settings, for admins.** `POST /api/wealth/accounts` (201 with the
  account), `PUT /api/wealth/accounts/{id}` (every setting sent: a missing institution or owner clears it; active
  accounts only), `POST …/{id}/archive` and `…/{id}/restore`; editing, archiving and restoring go to the admin audit
  log, with ids only (the user's choice: a kind or an owner changes the family's figures). An account's kind may change
  at any time, its history then counting as the new kind (the user's choice). The settings' rules are Domain's
  (`AccountRules`), for the history import to check too.
- **Implemented (#178, part 3): the records' writes, for everyone signed in** (the user's choices).
  - `POST /api/wealth/entries`: one record, under the id the app made (201; a retry saves nothing new and answers 200
    with the record).
  - `PUT /api/wealth/entries/{id}`: its date and values (204).
  - `DELETE /api/wealth/entries/{id}` (204).
  - `PUT /api/wealth/entries`: «Actualizar saldos», several accounts' values on one date, each account's record that
    day added or replaced, all or none (204).
  - A date from 2000 to the family's today: Bogotá's date, UTC−5 all year, so an evening can't note tomorrow (the
    user's choice; movements and income keep their window).
  - A value of 0 or more; a new contribution only for a followed account, though an edit may keep one stored before
    it stopped being followed (the user's choice: nothing is rewritten, and following it again brings its figures
    back); never more taken out than there was; one record an account a day (a single add on a taken day is a 409).
  - Only an active account's records change (restore it first). The account is held while a record is written, so
    an archive at the same moment either waits for it or refuses it.
  - Accepted edge, as for income and movements: a retry after someone deleted the record saves it again.
  - Each write is logged with ids only, as movements are; a day's save lists its accounts (the user's choice: so it
    can be told whose values were replaced).
- **Implemented (#179, part 1): «Patrimonio» and its «Resumen» tab, read only.** In the sidebar (under «Más» on the
  phone).
  - Net worth with its change this month and over a period chosen with one control, «12 meses · Este año · Todo» (the
    user's choice: the last 12 months, this calendar year from last December's end, or since the first record), which
    also sets the chart's months.
  - The chart: each month's figures on hover, or from the keyboard and screen readers: the chart is a slider, one Tab
    stop, its arrows going month by month, each month's figures its value (the user's choices). This month is the API's, the family's date, whatever a device's clock says.
  - «En qué está»: each class's amount and its share of what the family has, the shares adding up to 100 % as the
    app's do («< 1 %» for a small one); debts, a share of it alone, a small one «< 1 %» too (none when nothing is held).
    The user's choices.
  - Every active account by what it is (Domain's `AccountClasses`: available, savings and funds, investments,
    pensions, assets, debts; a class, not to be mixed up with a group, an institution's accounts), with its owner, its value and its change this month (an asset: when its value was last set; a
    provider's assets, the least recent, none if one has no value yet); a provider's accounts are one line that opens to them. A change over a
    period that can't go back as far reads «frente a» the first month noted. The period's rule is Domain's too
    (`NetWorthChanges`).
  - `GET /api/wealth` gained net worth at each month's end, from the first record's month to this one
    (`NetWorth.ByMonth`), and each account's value at this month's start (the family's date).
  - «Actualizar saldos» comes with #181.
- **Implemented (#179, part 2): admins manage the accounts on «Patrimonio»**, as in Categorías (the user's choice):
  «Nueva cuenta» in the header, each account's row a menu (Editar, Archivar), and «Mostrar archivadas» (shown when
  there are any) listing the archived accounts under the classes, each with «Restaurar». A provider's line has no menu;
  its accounts' rows do. Members see none of it.
  - The form asks for every setting (the user's choice): name, kind, institution (typed, the ones in use suggested,
    archived accounts' too, so a provider's accounts group together), owner (the family, an active member, or the
    account's own owner if no longer active, which an edit may keep), and, for an account the family has, whether its
    return is followed and its fixed monthly contribution (optional, more than 0). For a debt or a card those two are
    hidden and sent as none. An edit sends every setting, as the API asks.
  - Archiving asks first and says it is done only at a latest value of 0; until a record can be written from a screen
    (#180, #181), an account holding a value can't be archived from here (the API says why).
- **Implemented (#180, part 1): the «Inversiones» tab.** The two tabs each have their own address (`/wealth`,
  `/wealth/investments`), so going back lands on the one left; the arrows, Home and End move between them.
  - What every followed account is worth together, what was put in, the gain (and its share of what was put in), and
    the XIRR since the start and over the last 6 months; a chart of the value against what was put in, over the same
    period control as «Resumen»'s (the user's choice), one period for both tabs. `GET /api/wealth` gained the followed
    accounts' figures at each month's end (`Returns.ByMonth`, one linear walk, the user's choice); the period's months
    are Domain's (`WealthPeriods`), «Resumen»'s too.
  - The followed accounts by group, each group with what it earned together (its XIRR from the pooled flows), and
    each account with its owner, what was put in, its value, its gain and its XIRR; archived ones too, dimmed, so the
    rows add up to the group (the user's choice). On a phone, what each account put in gives way (the group's line
    still says it).
  - Both tabs' charts are one component (`LineChart`), a slider for the keyboard and screen readers as «Resumen»'s.
- **Changed (#203): the charts' axis and «Resumen»'s columns** (the user's choices, from a mock-up).
  - Both tabs' charts, and an account's, have a Y axis: round figures («$ 60 M», «$ 500 mil») with a faint line at each,
    on a scale fitted to the values (`AxisScale`), not from zero, which would flatten the changes. On a phone the chart
    is taller than on a wide screen's shape; where it is narrow, it names every other month and the box over a month
    stays within it.
  - «Resumen»'s cards are two columns, each its own: opening a provider's accounts moves only the cards under it. On a
    phone they stay one column in the classes' order.
- **Implemented (#180, part 2): an account's page** (`/wealth/accounts/{id}`), for every account, opened from its name
  on either tab (the user's choices).
  - Its value (what is owed, for a debt or a card), and for a followed account what was put in, the gain and both
    XIRRs; its chart over the same period control (the value against what was put in, or the value alone); its
    records, newest first, a followed account's with each one's contribution and what the account had earned by then
    (its gain and XIRR to date).
  - `GET /api/wealth/accounts/{id}` gained the account's months (`Returns.ByMonth`) and, on each record, its gain and
    XIRR to date (`Returns.ByRecord`; none for an account not followed), the user's choice.
  - Any member adds a record («Nuevo registro»: the date, today by default and never after today, the value, and for a
    followed account the contribution or withdrawal, with the value after shown as it is typed), or edits or deletes
    one (asked first) from its row (the user's choices). An archived account's records stay as they are.
  - So a closing 0 can now be noted, and an account that held money archived from the screens.
- **Changed (#204): the last 12 months, and each record's change** (the user's choices, from a mock-up).
  - The XIRR over the last 12 months next to the one over the last 6, on «Inversiones» and on an account's page
    (`Returns.TwelveMonthsXirr`).
  - A followed account's records have a «Cambio» column: what it gained or lost since the record before, without the
    contribution, in pesos and as a share of the value then, as the workbook had it (`Returns.ByRecord`). It alone is
    green or red: every gain to date was green, which said nothing of how a month went. The gain to date
    reads «Ganancia total». On a phone the change takes the XIRR's place; there, and in a window under 1200 px, the
    contribution goes under the value, so large amounts fit.
  - A share that rounds to nothing shows no sign («0,0 %»), here and in the gain's caption.
- **Changed (#227): the volatility beside the XIRR** (the user's choices, from a mock-up), so accounts can be compared by
  what they earned and by how bumpy it was (`Returns.Volatility`, `Returns.TwelveMonthsVolatility`, `Swings`).
  - On «Inversiones»' total and on an account's page, under the XIRR since the start and under the last 12 months'; not
    under the last 6 months', too few changes to say. On «Inversiones»' list, small under each account's XIRR («vol.
    5,9 %»), since the start. The worst month was left out.
  - Accepted (the user's choices): a contribution far larger than what the account held, noted after it had earned
    something, reads as a jump, as the change stays a share of the value before, like «Cambio»; and in a total, an account
    noted every few months brings its growth all at once, so the total reads bumpier than it was.
  - Information only: «Repartir el ahorro» doesn't use it. Rises count as much as falls, and it only knows the past.
- **Implemented (#181): «Actualizar saldos»** (`/wealth/update`), from «Patrimonio»'s header, for any member, phone
  first (the user's choices).
  - One date for the whole screen: the family's today, or «Fin del mes pasado», or another day until today.
  - Every active account by class, as on «Resumen», with its latest value and date: its value today (what is owed,
    for a debt or a card), and for a followed account the part of it put in (+) or taken out (−), its value before
    worked out (the user's choice: the value as the statement shows it, contributions included).
  - Only the accounts typed in get a record that day (the user's choice: an untouched one keeps its latest as it is,
    so an asset's «Revisado» stays true); «Guardar» sends them at once (`PUT /api/wealth/entries`), all or none.
  - The screen reads the date's records (`GET /api/wealth/entries?on=`): an account with a record that day starts from
    it, saying the save replaces it, and one already typed in takes that record's contribution when none is typed (the
    user's choices: so a contribution noted that day isn't lost); left as it is, nothing is saved for it. Until that
    day's records are read, nothing can be saved. A contribution taken from a day's record goes when the date changes (it
    would count twice), and nothing can be typed while a save is sent (both the user's choice).
  - A savings rubro feeds an account (`rubros.account_id`, `FedAccountId`), set in the rubro's dialog in Categorías
    (admins), from the accounts it can feed and the one it feeds now (`GET /api/rubros/{id}/accounts`): only a rubro under a savings category,
    an active account whose return is followed (one linked before may stay as it is); several rubros may feed one
    account. The rubro's edit sends every field, so a rename sends the link as it is. A category that stops being
    savings, or a concept moved out of one, leaves its rubros feeding none (the user's choice); a link set at that
    moment waits for the change, then goes with it.
  - What was logged in the date's month in an account's rubros (`GET /api/wealth/logged-contributions?month=`, net of
    refunds, archived rubros too) is offered under its contribution, «Del presupuesto en noviembre: $ 700.000 ·
    Usar», used with a tap (the user's choice: never by itself); an answer for a month no longer chosen is left.
- **«Actualizar saldos»:** one screen, monthly, to note every account's value on a date (and, for a followed account,
  its contribution), feeding both tabs; an account's page adds a single record. A savings rubro can point at an
  account: what the budget logged there that month (D14) is already written as that account's contribution, for the
  user to confirm or change (the user's choice: never created by itself, so a refund or a mistake doesn't reach the
  investment). The record keeps only the amount confirmed, no link to the movements (#178, the user's choice).
- **Repartir el ahorro del mes** (the sheet's allocation helper), the phase's last part: an account can have a fixed
  monthly contribution (paid automatically); what the budget left in savings that month, minus the fixed ones, is
  split across the followed accounts in proportion to their XIRR, as the sheet does (fixed percentages may come
  later), and offered as their contributions in «Actualizar saldos».
- **Implemented (#183): «Repartir el ahorro»** (`SavingsSplit`), a card on «Actualizar saldos»; the user's choices:
  - **Two steps, as the sheet:** first between the institutions, by the simple average of their accounts' XIRRs, then
    in each between its accounts, by theirs. In one step, an institution with many accounts would take most of it. The
    groups are the accounts' institutions, so changing an account's institution changes the split; a group of its own
    for the split, or fixed percentages, can come later. The accounts without an institution are one group.
  - The XIRR is the one since the start, as on «Inversiones»: a change in how an account does moves its part slowly.
  - **The amount** is the month's budget for the savings categories with what they carried, whatever was already logged,
    less the fixed contributions of the active accounts; it can be changed (one typed and not calculated isn't saved). An account with a fixed
    contribution gets no part (if its return is followed, it is offered the fixed one), and doesn't count in its
    institution's average.
  - **An XIRR of 0, negative or not known yet** gets nothing; its part goes to the others. In its institution's average a
    negative one counts and an unknown one doesn't; an institution whose average isn't above 0 gets nothing.
  - **Whole pesos** that add up to the amount: the pesos left by rounding down go to the parts that lost the most
    (`WholeParts`, which the screens' percentages use too).
  - **Calculated with a button, «Calcular»**, and kept as they are until «Recalcular»: noting a balance moves the XIRRs, so
    parts calculated again after each save would move while they are being invested (in the sheet, the family copies
    the values aside).
  - Each part is offered under its account's contribution, used with a tap, as what the budget logged is (offered once
    when both are the same).
  - **Each calculation is kept** (`split_calculations`, `split_parts`): any member calculates, and every «Calcular» adds
    one to the month, none replaced or deleted, so both see the same parts on their phones, days later too. The API
    does it (`POST /api/wealth/splits/{month}` with the amount, under an id the app makes), by the returns saved then.
    `GET /api/wealth/splits/{month}` lists the month's, the last first, for the short history (the user's choice: date, who
    and amount, and what each account got; only the last one is offered).
  - **A part already noted isn't offered again** (the user's choice): any contribution noted in the account that month
    marks its part as done, whatever its amount or date, even from before the calculation; a second one is typed by hand. The same
    amount from the budget isn't offered then either: it would note the same money twice.
  - **On the screen:** «Calcular» sends the amount, and under the card are the month's calculations: the last one, and the
    earlier ones behind «Cálculos anteriores», each opening to what each account got. A part noted already says «Aporte
    anotado el 12 dic» instead of «Usar». A calculation sent again after no answer is kept once.
    Until the month's calculations are read, «Calcular» can't be used (the user's choice): it would replace the parts
    the other member may be investing by.
- **The history:** imported from the investments workbook and the budget workbook's net-worth tab with the admin tool, as
  D30's import (read locally, applied on the server) but all of it, not only 2026: the charts and XIRR start with
  years of data.
- **Implemented (#182, part 1): the history's local reader**, `Teddy.Import wealth`, with D30's rules for the
  file it writes (outside any git repository, its name ending in `.import.json`).
  - What the sheets don't say (which account each tab or row is, its kind, institution and owner) comes from a JSON file
    that is never committed: it names the members, so its name must end in `.accounts.json` (gitignored, and left out of
    the image's build; the user's choice). A tab or row left out of it isn't imported, and is noted; a
    misspelled setting is refused.
  - **The investments workbook:** one followed account a tab. The sheet's value is the one after the contribution, so a
    day's rows (the value, then the contribution) are one record: the contribution their sum, the value before what the
    last row says less that. A first row worth more than was put in keeps the difference as its value before, which
    counts as put in (above): that account's XIRR comes out a little under the sheet's.
  - **The net-worth tab:** only the accounts the investments workbook doesn't have (banks, cash, assets), each month's
    value noted on its 1st. An asset's first value can also be noted on an earlier day (`heldSince`): the tab only has
    one year, and net worth would jump the month it starts (the user's choice).
  - **Not read:** the savings tab, which repeats the investments workbook's values; an old account already closed, left
    out by the user's choice.
  - The report puts each followed account's figures next to its tab's (put in, value, XIRR), and all of them together,
    pooled, next to the sheet's average weighted by value.
- **Implemented (#182, part 2): applying it**, `import-wealth --by "<member>" [--dry-run]` in the admin tool, with the
  file piped in, as D30's `import`: the same transaction, locks, "busy" refusal and dry run.
  - It refuses if the app has any account yet, archived ones included (the user's choice: nothing was entered by hand),
    so running it twice can't double anything.
  - The file isn't trusted: every setting and record is checked again with the app's own rules, and the first problem
    is refused by its place in the file (`accounts[2].records[7].contribution`). A misspelled setting is refused too,
    and an account needs at least one record.
  - It prints each account's figures as the app calculates them: a followed one's to compare with the reader's report,
    which has the sheet's, and any other's value with the net-worth tab. The steps are in `docs/deployment.md`.
- **Who sees it:** everyone signed in sees every account (the budget is pooled, D1); any member notes values; only
  admins create, edit or archive accounts.
- **Not now:** a chart per group, a mark for money that can be taken out quickly, fixed-percentage allocation, and the
  time-weighted return fund managers publish (the user's choice).

## Open

(none)
