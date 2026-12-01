import fs from 'node:fs';

const args = process.argv.slice(2);
const opt = (name) => { const i = args.indexOf(name); return i === -1 ? null : args[i + 1]; };
const out = opt('--out');
const repo = opt('--repo') || process.env.GITHUB_REPOSITORY;
if (!out || !repo) { console.error('Usage: build-releases.mjs --out <file> [--repo owner/name]'); process.exit(2); }

const headers = { Accept: 'application/vnd.github+json', 'X-GitHub-Api-Version': '2022-11-28', 'User-Agent': 'avistry-pages' };
if (process.env.GITHUB_TOKEN) headers.Authorization = `Bearer ${process.env.GITHUB_TOKEN}`;

async function api(url) {
  const r = await fetch(url, { headers });
  if (!r.ok) throw new Error(`${r.status} ${url}`);
  return r.json();
}

function kind(name) {
  if (name.endsWith('.unitypackage')) return 'unitypackage';
  if (name.endsWith('.zip')) return 'zip';
  return null;
}

const all = [];
for (let page = 1; page <= 10; page++) {
  const batch = await api(`https://api.github.com/repos/${repo}/releases?per_page=100&page=${page}`);
  all.push(...batch);
  if (batch.length < 100) break;
}

const releases = [];
for (const r of all) {
  if (r.draft) continue;
  const files = r.assets.filter((a) => kind(a.name)).map((a) => ({
    kind: kind(a.name), name: a.name, url: a.browser_download_url, size: a.size, downloads: a.download_count
  }));
  let sums = null;
  const meta = r.assets.find((a) => a.name === 'latest.json');
  if (meta) {
    try {
      const m = await (await fetch(meta.browser_download_url)).json();
      sums = { sha256: m.sha256 || null, virustotal: m.virustotal || null };
    } catch (e) {}
  }
  const version = String(r.tag_name || '').replace(/^v/, '');
  releases.push({
    version,
    tag: r.tag_name,
    name: r.name || r.tag_name,
    date: (r.published_at || r.created_at || '').slice(0, 10),
    // A suffixed version is a Dev build even if the GitHub flag was missed, the same rule the editor uses.
    prerelease: !!r.prerelease || version.includes('-'),
    url: r.html_url,
    downloads: files.reduce((n, f) => n + f.downloads, 0),
    files,
    sha256: sums && sums.sha256,
    virustotal: sums && sums.virustotal
  });
}
// Newest version first by semver, not by date: a Dev build of 0.4.0 can be published after a 0.3.1 fix.
const semver = /^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$/;
const parse = (v) => {
  const [core, pre = ''] = v.split(/-(.+)/);
  return { nums: core.split('.').map(Number), pre: pre ? pre.split('.') : null };
};
const compare = (a, b) => {
  const x = parse(a), y = parse(b);
  for (let i = 0; i < 3; i++) if (x.nums[i] !== y.nums[i]) return x.nums[i] - y.nums[i];
  if (!x.pre || !y.pre) return x.pre ? -1 : y.pre ? 1 : 0;
  for (let i = 0; i < Math.max(x.pre.length, y.pre.length); i++) {
    const p = x.pre[i], q = y.pre[i];
    if (p === undefined) return -1;
    if (q === undefined) return 1;
    const bothNum = /^\d+$/.test(p) && /^\d+$/.test(q);
    const d = bothNum ? Number(p) - Number(q) : p < q ? -1 : p > q ? 1 : 0;
    if (d) return d;
  }
  return 0;
};
releases.sort((a, b) => {
  const x = semver.test(a.version), y = semver.test(b.version);
  if (x && y) return compare(b.version, a.version);
  if (x !== y) return x ? -1 : 1;
  return a.date < b.date ? 1 : a.date > b.date ? -1 : 0;
});

// "latest" drives every download button and version label on the site, so a Dev build never takes it.
const latest = releases.find((r) => !r.prerelease && semver.test(r.version)) || null;
const data = {
  generated: new Date().toISOString(),
  repo,
  latest: latest ? latest.version : null,
  total_downloads: releases.reduce((n, r) => n + r.downloads, 0),
  releases
};
fs.writeFileSync(out, JSON.stringify(data, null, 1) + '\n');
console.log(`releases.json: ${releases.length} releases, ${data.total_downloads} downloads, latest ${data.latest}`);
