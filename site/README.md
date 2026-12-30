# Project site

Live at https://nand-watch-site.vercel.app/

The one-page site for people who find the repository: what NAND Watch does,
every page of the app drawn live, how it works, privacy, how to install it, and
a short FAQ. Built on the **Onyx** design system, in the same shape as the Data
Usage, Screen Time, AI Usage and Internet Speed Meter sites.

| | |
|---|---|
| Built with | [Astro](https://astro.build) 7, static output; Geist from Fontsource, self-hosted, so a visit contacts nobody else |
| Design | Onyx tokens in `src/styles/onyx.css`, copied unchanged from the Onyx repo: refresh it there, never edit it here |
| Accent | Onyx's blue, its default and the app's own |
| Icons | Lucide shapes in `src/lib/icons.js`; no icon library ships |
| Charts | `src/components/Charts.astro` and `src/scripts/charts.js`: drawn from a fixed seed, nobody's drives. The invented history follows `nandwatch demo-data` (`src/NandWatch.Cli/DemoCommand.cs`); words, order and rules follow the app's pages (`src/NandWatch.App/Views/`, `Charting/`, `src/NandWatch.Core/Query/`, `View/`), so a change there changes them here |
| Screenshots | The hero's two, from `docs/screenshots/`, the README's own, dark or light by theme; Astro resizes them |

**Phones get the desktop layout, zoomed out to fit**: a `width=1280` viewport
with no initial scale. The narrow styles stay for a narrow desktop window.

## Build and preview

Needs Node.js 22.12 or newer (Astro's `engines`). From `site\`:

```bash
npm ci
npm run build
npm run preview
```

`npm run build` writes `dist/` (git-ignored) and then runs
`scripts/check-csp.mjs`, which fails if the page holds an inline script the
Content-Security-Policy does not allow (below). `npm run preview` serves
`dist/` at http://localhost:4321.

`overrides` in `package.json` holds `css-select` at 7.0.0 and `css-what` at
8.1.0, which clears the security advisories on them and on `domutils`; drop
them once Astro's `svgo` asks for these or newer.

## Deploying on Vercel

Import the public repository with Root Directory `site`; everything else is in
`vercel.json`: the Astro build, the security headers and when to build at all.

- **CSP.** Scripts load only from the site itself, plus the one inline theme
  snippet in `src/layouts/Base.astro` (it must run before first paint), allowed
  by its hash. Edit that snippet and the build prints the new hash to put in
  `vercel.json`. Styles allow `'unsafe-inline'`: the charts colour their shapes
  through style attributes.
- **A push builds only when the site could have changed**: something under
  `site/`, `docs/screenshots/`, `docs/social-preview.png` or
  `Directory.Build.props` (the footer's version) differs from the last
  successful deployment (`ignoreCommand`; exit 0 skips). With no previous
  deployment it builds. Any other file the site starts reading from must be
  added to that list.
- Link previews use the repository's social card (`docs/social-preview.png`),
  with absolute URLs from `VERCEL_PROJECT_PRODUCTION_URL`.
- `public/favicon.svg` is a copy of the app's icon
  (`src/NandWatch.App/Assets/app-icon.svg`): copy it again if the icon changes.
