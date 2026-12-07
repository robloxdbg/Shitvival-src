# Agent Brief — 2024 Roblox Website and Backend Reconstruction

## Mission

Build a historically accurate, self-hosted reconstruction of the 2024 Roblox website and
its supporting website backend.

The current phase is **website + backend only**. Do not introduce the 3D rendering system,
custom RCC, patched game client, game joining, or Studio compatibility in this phase.
Keep the architecture clean enough that those systems can be integrated later, but do not
start implementing them now.

The goal is to reproduce the evidenced 2024 website experience as faithfully as the
available historical material permits: page structure, styling, assets, navigation,
loading states, interactions, timing, route behavior, and logged-in/logged-out differences.

Do not make a generic Roblox-inspired website. Do not mass-generate pages. Do not invent
missing UI, interactions, data, assets, or behavior.

## First decision: choose the best starting order

Inspect the repository and available evidence first. Then decide whether frontend recovery
or backend foundations should be done first. You may choose the order based on dependencies,
but explain the decision briefly in a project plan and then execute it. Do not ask the owner
to choose unless a genuinely blocking decision cannot be inferred.

## Evidence-first page policy — mandatory

A page may only be implemented when at least one of these exists:

1. A recoverable historical page capture (HTML and, where available, its original CSS,
   JavaScript, fonts, images and other referenced resources), with its source and date
   recorded; or
2. A dated screenshot or recording that clearly shows the 2024 page.

For every page, follow this order:

1. Search the supplied files and archives.
2. Search the listed public archives and historical capture sources.
3. Verify the capture date and original URL.
4. Recover original files and original assets wherever available.
5. If no usable page source exists but a dated screenshot/recording exists, reconstruct
   only what that evidence supports, as closely as possible.
6. If neither a usable capture nor a screenshot/recording can be found, do not create the
   page. Mark it `SKIPPED_NO_REFERENCE`, record what was searched, and continue to the
   next task.

A missing page is not permission to invent a plausible page. Do not generate placeholder
pages merely to make a sitemap look complete. Do not fill gaps with modern Roblox UI.

## Original assets only — absolute rule

Do not generate images, icons, logos, illustrations, textures, avatars, banners, fonts,
sounds, or other visual assets.

Use only original assets recovered from dated captures or otherwise verified as belonging
to the target 2024 experience. Preserve source URLs and provenance.

If an asset is missing:
- Search the historical captures and attachment archives.
- Search the recovered HTML/CSS/JS for the original asset URL or hash.
- If it still cannot be recovered, leave the asset unresolved and document it.
- Never replace it with AI-generated art, stock art, emoji, generic icons, or a hand-made
  approximation.

For reconstructed CSS/layout, use original recovered assets. CSS written to reproduce
measured layout is allowed; inventing visual assets is not.

## Historical accuracy requirements

For each page that has sufficient evidence, preserve and test:

- Exact page layout, dimensions, spacing, typography, colors and responsive behavior.
- Original navigation structure and route destinations.
- Loading indicators, skeletons, loading sequence and visible transition states.
- Buttons, forms, menus, dropdowns, tabs, modals, tooltips and other interactions.
- Validation rules, error states, empty states and success states.
- URL/query/hash behavior and browser history behavior.
- Page-specific data presentation and sorting/filtering behavior.
- Requests, API response shapes and meaningful request ordering where evidence exists.
- Logged-out and logged-in variants, including differences in navigation and available
  controls.
- Timing behavior where recordings, source code or repeatable measurements support it.

Do not assume a screenshot reveals hidden behavior. For behavior that cannot be established
from evidence, record it as unknown rather than pretending it is exact.

"Byte-identical to 2024 Roblox" is the aspiration, not a claim to make casually. Preserve
recovered original files byte-for-byte in a read-only reference archive and use hashes to
verify them. For reconstructed code, document that it is a compatibility implementation,
not an original byte-identical file. Measure visual and behavioral fidelity instead of
asserting it.

## Shared navigation and authentication states

The navigation/sidebar must be implemented as a shared site shell, not independently
recreated on every page.

However, the signed-out and signed-in experiences are distinct. Implement explicit
authentication-aware variants of the shared navigation:
- Signed-out navigation and sidebar state.
- Signed-in navigation and sidebar state.
- Shared elements remain shared where the 2024 references show they are shared.
- Differences in labels, links, menus, account controls, visibility, active states and
  layout must match the corresponding 2024 evidence.

Do not force the signed-in sidebar onto signed-out pages or vice versa. Do not assume all
pages use the same shell; verify each page against its historical reference.

## Backend and database

Build a real backend and database, not hardcoded frontend-only mock data.

First identify the website features evidenced by the recovered 2024 pages. Design the
backend around those features, with clear API contracts and persistence.

Potential domains to investigate (implement only when supported by page evidence):
- Accounts and authentication.
- User profiles and profile settings.
- Friends/following and social relationships.
- Avatar appearance and inventory.
- Catalog items and ownership.
- Groups and memberships.
- Experiences/games and metadata.
- Search and discovery.
- User-generated content metadata.
- Notifications and messages, if present in the captured target scope.
- Moderation/reporting states where required by the website flows.

Requirements:
- Use a persistent relational database unless repository constraints strongly justify
  another choice.
- Create migrations and a documented schema.
- Enforce server-side validation and authorization; never trust client-submitted ownership,
  balances, permissions or identity.
- Keep secrets in environment variables; provide `.env.example` with placeholders only.
- Provide seed data only when clearly marked as development fixtures. Do not present fake
  data as recovered historical data.
- Separate recovered historical data from newly created local test data.
- Implement API response contracts that match recovered frontend expectations where
  practical, while routing all writes to the project's own backend.
- Add automated tests for authentication, authorization, validation, persistence and key
  website workflows.
- Do not copy live user data, credentials, cookies, session tokens or private information.

## Architecture and code quality

- Inspect the existing repository before changing it.
- Preserve working code; do not overwrite or scaffold over existing project structure
  without understanding it.
- Keep original captures in an immutable `reference/` directory (or equivalent).
- Keep reconstructed frontend code separate from recovered originals.
- Maintain a page/evidence registry with status, capture date, source URL, assets, behavior
  evidence, implementation status and known gaps.
- Maintain a component registry so shared header/sidebar/navigation is implemented once.
- Avoid duplicated page shells and avoid creating pages just to fill routes.
- Keep the frontend and backend modular, with documented API contracts.
- Add linting, formatting, type checking and tests appropriate to the existing stack.
- Do not put scratch files in `/tmp`; use a project-local `research/` or `work/` directory.

## Required working process

1. Inspect the repository, supplied `create.html`, and `screnshots.zip`.
2. Inventory every file inside the supplied archive. Identify what each HTML file and image
   appears to represent; do not assume its date without evidence.
3. Read the source links in `README.md`. Search Miikart 2024, its attachments, the GitHub
   mirror, Hamblo's requested 2022E cache, PageRewind and Wayback captures.
4. Build an evidence matrix before implementing pages.
5. Identify the shared navigation/header variants and authentication states from evidence.
6. Choose frontend-first or backend-first based on actual dependencies.
7. Implement a small, evidence-backed vertical slice end-to-end, including its backend
   persistence and tests.
8. Compare the implementation against the reference and correct discrepancies.
9. Expand to the next evidence-backed page and repeat.

Do not stop after writing a plan. Continue executing the work queue. Work through every
recoverable page and backend feature in scope. When a page has no usable source or screenshot,
mark it skipped with the reason and continue. If blocked by missing evidence, credentials,
external access, or an unavailable dependency, document the blocker precisely and work on
other unblocked tasks. Never fabricate progress or claim full completion while blockers
remain.

## Definition of done for this phase

The website/backend phase is complete only when:
- Every page in the agreed evidence-backed scope has been implemented or explicitly marked
  `SKIPPED_NO_REFERENCE`.
- Every implemented page has a source record and visual/behavioral test notes.
- Shared navigation has verified signed-out and signed-in variants where evidence exists.
- Loading states and interactions have been tested against available references.
- Backend persistence, migrations, validation, authorization and key workflows are tested.
- Recovered original assets and files retain provenance and integrity hashes.
- Known mismatches and unknown behaviors are documented.
- No generated assets or unsupported invented pages have been introduced.

Do not begin RCC, 3D rendering, client joining, game simulation or Studio work until this
website/backend phase is explicitly reviewed and accepted.
