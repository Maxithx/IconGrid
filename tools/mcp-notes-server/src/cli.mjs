#!/usr/bin/env node
// IconGrid project checks, runnable WITHOUT an MCP client (CI, pre-commit, or the agent itself).
//
//   node tools/mcp-notes-server/src/cli.mjs                # all checks
//   node tools/mcp-notes-server/src/cli.mjs arch           # architecture only
//   node tools/mcp-notes-server/src/cli.mjs arch --verbose # include files that pass
//   node tools/mcp-notes-server/src/cli.mjs index          # regenerate .local-state/index.md
//   node tools/mcp-notes-server/src/cli.mjs --workspace "D:/clone"
//
// Exit code: 0 = all enforced checks pass, 1 = at least one violation.
// XAML hardcoded Danish is reported as a warning only (documented pre-existing lines).
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { createChecks } from './checks.mjs';

const scriptDir = path.dirname(fileURLToPath(import.meta.url));

function parseArgs(argv) {
  const options = { command: 'all', verbose: false, workspace: null };
  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === '--verbose' || arg === '-v') {
      options.verbose = true;
    } else if (arg === '--workspace') {
      options.workspace = argv[++i] ?? null;
    } else if (!arg.startsWith('-')) {
      options.command = arg;
    }
  }
  return options;
}

const options = parseArgs(process.argv.slice(2));
const workspace =
  options.workspace ?? process.env.ICONGRID_WORKSPACE ?? path.resolve(scriptDir, '..', '..', '..');

const checks = createChecks(workspace);
const failures = [];
const output = [];

output.push(`IconGrid checks - workspace: ${workspace}`);

async function runArchitecture() {
  const result = await checks.architectureResult(options.verbose);
  output.push('');
  output.push('=== Architecture rules ===');
  output.push(await checks.architectureReport(options.verbose));
  if (result.violations > 0) {
    failures.push(`architecture: ${result.violations} violation(s)`);
  }
}

async function runLocalization() {
  const text = await checks.localizationReport();
  output.push('');
  output.push('=== Localization completeness ===');
  output.push(text);
  if (text.includes('MISSING')) {
    failures.push('localization: en/da keys out of sync');
  }
}

async function runVersion() {
  const text = await checks.versionReport();
  output.push('');
  output.push('=== Version consistency ===');
  output.push(text);
  if (/mismatch/i.test(text) || /\?/.test(text) || /WARN /.test(text)) {
    failures.push('version: inconsistent or missing version string');
  }
}

async function runSecurity() {
  const text = await checks.gitSecurityReport();
  output.push('');
  output.push('=== Git security ===');
  output.push(text);
  if (text.includes('DANGER') || text.includes('failed')) {
    failures.push('git security: secrets or git error');
  }
}

async function runXamlDanish() {
  const text = await checks.xamlDanishReport();
  output.push('');
  output.push('=== XAML hardcoded Danish (warning only, never fails the run) ===');
  output.push(text);
}

/**
 * Regenerates `.local-state/index.md`: one line per note with title, status, last_verified and tags,
 * read from the note's front-matter (falling back to its first heading). This is what keeps a fresh
 * session from reading every note: open the index, then one file.
 */
async function runIndex() {
  const fs = await import('node:fs/promises');
  const localState = path.join(workspace, '.local-state');
  const indexPath = path.join(localState, 'index.md');
  const entries = [];

  // Only our own note folders: the workspace root of .local-state plus topics/, sessions/,
  // archive/. Third-party folders (e.g. PresentMon-reference/) must not appear in the index.
  const noteFolders = ['', 'topics', 'sessions', 'archive'];

  async function collect(folder) {
    const dir = folder ? path.join(localState, folder) : localState;
    let items;
    try {
      items = await fs.readdir(dir, { withFileTypes: true });
    } catch {
      return;
    }
    for (const item of items) {
      if (!item.isFile() || !item.name.toLowerCase().endsWith('.md') || item.name === 'index.md') {
        continue;
      }
      const full = path.join(dir, item.name);
      const text = await fs.readFile(full, 'utf8');
      const rel = path.relative(localState, full).split(path.sep).join('/');
      const heading = text.match(/^#\s+(.+)$/m);
      const front = {};
      const block = text.match(/^---\r?\n([\s\S]*?)\r?\n---/);
      if (block) {
        for (const line of block[1].split(/\r?\n/)) {
          const kv = line.match(/^([A-Za-z_]+):\s*(.+)$/);
          if (kv) {
            front[kv[1].toLowerCase()] = kv[2].trim();
          }
        }
      }
      entries.push({
        rel,
        title: front.title ?? (heading ? heading[1].trim() : item.name),
        status: front.status ?? '',
        verified: front.last_verified ?? '',
        tags: front.tags ?? '',
      });
    }
  }

  for (const folder of noteFolders) {
    await collect(folder);
  }
  entries.sort((a, b) => a.rel.localeCompare(b.rel));

  const lines = [
    '# .local-state index (generated)',
    '',
    'Generated by `node tools\\mcp-notes-server\\src\\cli.mjs index` — do not edit by hand.',
    'Read this first, then open only the note you need.',
    '',
    '| Note | Title | Status | Last verified | Tags |',
    '|---|---|---|---|---|',
  ];
  for (const e of entries) {
    lines.push(`| \`${e.rel}\` | ${e.title} | ${e.status} | ${e.verified} | ${e.tags} |`);
  }
  lines.push('');

  await fs.writeFile(indexPath, lines.join('\n'), 'utf8');
  output.push('');
  output.push(`=== Index regenerated ===`);
  output.push(`${entries.length} notes -> ${indexPath}`);
}

const commandMap = {
  all: async () => {
    await runArchitecture();
    await runVersion();
    await runLocalization();
    await runSecurity();
    await runXamlDanish();
  },
  arch: runArchitecture,
  architecture: runArchitecture,
  loc: runLocalization,
  localization: runLocalization,
  version: runVersion,
  security: runSecurity,
  xaml: runXamlDanish,
  index: runIndex,
};

const run = commandMap[options.command];
if (!run) {
  console.error(
    `Unknown command "${options.command}". Use: all | arch | loc | version | security | xaml | index`
  );
  process.exit(2);
}

await run();

output.push('');
output.push(
  failures.length === 0 ? 'RESULT: PASS - no enforced violations.' : `RESULT: FAIL - ${failures.join('; ')}`
);
console.log(output.join('\n'));
process.exit(failures.length === 0 ? 0 : 1);
