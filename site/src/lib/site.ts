// The app's version, from the file a release bumps, so the footer names the
// latest release. vercel.json rebuilds the site when that file changes.
import buildProps from '../../../Directory.Build.props?raw';

const version = buildProps.match(/<Version>([^<]+)<\/Version>/)?.[1];
if (!version) throw new Error('No <Version> in Directory.Build.props');

/** The public repository: every outbound link on the page points into it. */
export const REPO = 'https://github.com/naimulnashid/nand-watch';

const file = (path: string) => `${REPO}/blob/main/${path}`;

export const SITE = {
  name: 'NAND Watch',
  // The headline of a shared link; the browser tab shows the name alone.
  title: 'NAND Watch for Windows: how worn your SSDs are, kept on record',
  description:
    'A native Windows app that records the health counters of each NVMe drive every hour, ' +
    'and turns them into a pace, a projected end date and alerts.',
  author: 'Md. Naimul Hasan Nashid',
  version: `v${version}`,
};

export const LINKS = {
  repo: REPO,
  // The latest release page, not a file: asset names carry the version.
  download: `${REPO}/releases/latest`,
  releases: `${REPO}/releases`,
  issues: `${REPO}/issues`,
  license: file('LICENSE'),
  security: file('SECURITY.md'),
  setup: `${REPO}#installation-and-getting-started`,
  rst: `${REPO}#intel-rst`,
};
