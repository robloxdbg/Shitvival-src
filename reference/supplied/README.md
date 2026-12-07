# Roblox 2024 Website + Backend Reconstruction — Source Pack

This package is a clean starter bundle for researching and reconstructing the 2024-era
Roblox website and its supporting backend.

## Included files

- `create.html` — HTML file supplied by the project owner. Its filename is preserved.
- `screnshots.zip` — screenshot/reference archive supplied by the project owner. Its filename
  is preserved exactly as uploaded. It contains 31 files, including HTML captures and image
  references; inspect the archive before treating any item as a confirmed 2024 reference.
- `AGENT_PROMPT.md` — the project brief to give Claude Code / the coding agent.
- `README.md` — this source index and usage notes.

## Source links

### Primary 2024 frontend research archive

- Miikart archive root: https://archive.miikart.co/
- Miikart 2024 archive folder: https://archive.miikart.co/2024/
- Miikart 2024 research HTML: https://archive.miikart.co/2024/2024.html
- Miikart 2024 attachments: https://archive.miikart.co/2024/2024.html_Files/
- ROBLOX Frontend Research GitHub mirror: https://github.com/hdhw/RobloxFrontend
- GitHub 2024 folder: https://github.com/hdhw/RobloxFrontend/tree/main/2024

The GitHub project describes each year folder as an offline research/chat export with
attachments. Those attachments may include screenshots, videos, archived site caches,
HTML/HTM, CSS, JavaScript, fonts and other files. Treat each file's date and provenance
as something to verify; a folder named `2024` does not automatically mean every attachment
is a website capture from 2024.

### Hamblo archive

- Hamblo archive root: https://archive.hamblo.xyz/
- Hamblo Unsorted directory: https://archive.hamblo.xyz/Unsorted/
- Requested 2022E cache: https://archive.hamblo.xyz/Unsorted/2022E%20cache/

The 2022E cache is useful as a nearby-era reference and for understanding shared legacy
frontend patterns, but it is not a substitute for 2024 evidence. Do not silently label
2022 files as 2024.

### Other historical references

- PageRewind Roblox homepage history: https://www.pagerewind.com/roblox
- PageRewind 2024 homepage image: https://www.pagerewind.com/roblox/img/2024.webp
- Internet Archive / Wayback Machine: https://web.archive.org/
- Wayback CDX API documentation: https://github.com/internetarchive/wayback/tree/master/wayback-cdx-server

PageRewind is useful for dated visual context, especially the 2024 homepage, but it is
not a complete HTML/CSS/JS website dump. Wayback captures vary by route and date; inspect
the original capture timestamp and replay behavior.

### Original Roblox reference domains

These are reference domains for identifying historical asset URLs and page dependencies.
They are not guarantees that a URL still serves the same 2024 asset:

- Roblox website: https://www.roblox.com/
- Roblox image CDN: https://images.rbxcdn.com/
- Roblox static JS CDN: https://js.rbxcdn.com/
- Roblox setup/download domain: https://setup.roblox.com/

## How to use this pack

1. Give `AGENT_PROMPT.md` to the coding agent together with this folder.
2. Inspect `create.html` and the contents of `screnshots.zip`; record their origin/date when
   known instead of assuming.
3. Browse the Miikart 2024 HTML and its attachments, then the GitHub mirror's 2024 folder.
4. Search Wayback captures for each target route and preserve timestamps.
5. Build a page inventory with evidence links, source-file paths, and confidence labels.
6. Only implement a page when there is a dated cached page or a dated screenshot/recording.
   If neither exists, mark it `SKIPPED_NO_REFERENCE` and move on without inventing a design.
7. Use only original/recovered assets. If a required original asset cannot be found, leave
   it unresolved rather than generating a replacement.

## Accuracy and provenance rules

- "2024" must mean an evidenced 2024 capture or a clearly documented reconstruction target.
- Keep recovered source files unchanged in an immutable `reference/` area; make integration
  copies elsewhere.
- Record original URL, capture timestamp, archive source, file hash and any transformations.
- Distinguish recovered original behavior from independently reimplemented behavior.
- A screenshot supports visual reconstruction, but not claims about unseen interactions,
  network behavior, or exact loading timing.
- Do not claim byte-identical or 1:1 behavior unless it has been measured and verified.
- Respect applicable ownership, licensing, privacy and access restrictions. Do not publish
  private data, credentials, session tokens, or unrelated personal information.
