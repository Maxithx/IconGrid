// Project checks for IconGrid (architecture, version, localization, git security, XAML Danish).
//
// This module has NO MCP dependency on purpose: the MCP server (index.js) and the CLI (cli.mjs)
// both import it, so the enforcement path works even when no AI client is connected. Everything
// is parameterised by the workspace root, so it can run against a clone anywhere.
//
// Guardrails live in `architecture-baseline.json` at the repo root (single source of truth):
//   - maxLinesPerFile      generic ceiling for every scanned .cs file
//   - strictLimits         per-file ceilings that are tighter than the generic one
//   - documentedTolerances files allowed to exceed their limit, with reason + review date.
//                          A tolerance may NOT grow, and an expired review date is a violation,
//                          so over-limit files stay visible instead of silently rotting.
import fs from 'node:fs/promises';
import path from 'node:path';

const BASELINE_FILE = 'architecture-baseline.json';

const DEFAULT_BASELINE = {
  maxLinesPerFile: 1500,
  scannedFolders: ['ViewModels', 'Views', 'Helpers', 'Controls', 'Models'],
  ignoreSegments: ['bin', 'obj', '.git', '.local-state', 'node_modules', 'publish', '_backups'],
  strictLimits: [
    { file: 'Views/Launcher/MainWindow.xaml.cs', maxLines: 1000, label: 'MainWindow code-behind (shell only)' },
    { file: 'ViewModels/MainViewModel.cs', maxLines: 1200, label: 'MainViewModel (composition root)' },
    { file: 'Helpers/Hardware/HardwareMonitorAgent.cs', maxLines: 1500, label: 'HardwareMonitorAgent (worker)' },
    { file: 'Helpers/Launcher/SystemMonitor.cs', maxLines: 1000, label: 'SystemMonitor (launcher monitor)' },
  ],
  documentedTolerances: [],
};

export async function fileExists(filePath) {
  try {
    const stat = await fs.stat(filePath);
    return stat.isFile();
  } catch {
    return false;
  }
}

/** Repo-relative path with forward slashes, used as the stable key everywhere. */
const relKey = (p) => p.split(path.sep).join('/');

const countLines = (text) => {
  // A trailing newline must not count as an extra line, so `Get-Content`/editor counts match.
  const normalized = text.replace(/\r?\n$/, '');
  return normalized.length === 0 ? 0 : normalized.split(/\r?\n/).length;
};

// Count method-like declarations in a C# file (rough heuristic, informational only).
export function countMethods(text) {
  const lines = text.split(/\r?\n/);
  let count = 0;
  for (const line of lines) {
    const trimmed = line.trim();
    if (
      trimmed.startsWith('//') ||
      trimmed.startsWith('/*') ||
      trimmed.startsWith('*') ||
      trimmed.startsWith('#') ||
      /^(public|internal|private)\s+(partial\s+)?(sealed\s+)?class\s/.test(trimmed)
    ) {
      continue;
    }
    const methodLike =
      /(?:public|private|protected|internal)\s+(?:static\s+|async\s+|virtual\s+|override\s+|sealed\s+|readonly\s+|partial\s+)*(?:[A-Za-z_][A-Za-z0-9_<>,.?\[\]\s]*)\s+[A-Za-z_][A-Za-z0-9_]*\s*\(/.test(
        trimmed
      );
    const isExpressionProperty = /\s*=>\s*/.test(trimmed) && !/\(\)\s*=>/.test(trimmed);
    if (methodLike && !isExpressionProperty) {
      count++;
    }
  }
  return count;
}

async function loadBaseline(root) {
  const fullPath = path.join(root, BASELINE_FILE);
  if (!(await fileExists(fullPath))) {
    return { ...DEFAULT_BASELINE, missing: true };
  }
  try {
    const parsed = JSON.parse(await fs.readFile(fullPath, 'utf8'));
    return {
      maxLinesPerFile: parsed.maxLinesPerFile ?? DEFAULT_BASELINE.maxLinesPerFile,
      scannedFolders: parsed.scannedFolders ?? DEFAULT_BASELINE.scannedFolders,
      ignoreSegments: parsed.ignoreSegments ?? DEFAULT_BASELINE.ignoreSegments,
      strictLimits: parsed.strictLimits ?? [],
      documentedTolerances: parsed.documentedTolerances ?? [],
      missing: false,
    };
  } catch (error) {
    return { ...DEFAULT_BASELINE, missing: false, parseError: error.message };
  }
}

async function collectCsFiles(root, folders, ignoreSegments) {
  const found = [];
  for (const folder of folders) {
    const fullDir = path.join(root, folder);
    let entries;
    try {
      entries = await fs.readdir(fullDir, { withFileTypes: true, recursive: true });
    } catch {
      continue;
    }
    for (const entry of entries) {
      if (!entry.isFile() || !entry.name.toLowerCase().endsWith('.cs')) {
        continue;
      }
      const fullPath = path.join(entry.parentPath || fullDir, entry.name);
      const rel = relKey(path.relative(root, fullPath));
      if (ignoreSegments.some((seg) => rel.split('/').includes(seg))) {
        continue;
      }
      found.push(rel);
    }
  }
  return found.sort();
}

/**
 * Machine-readable architecture result: one entry per reported file plus a summary.
 * Status: ok | tolerance | violation | violation-grown | violation-expired | resolved | missing.
 */
export function createChecks(workspaceRoot) {
  const root = workspaceRoot;

  async function architectureResult(includeOk = false) {
    const baseline = await loadBaseline(root);
    const strict = new Map(baseline.strictLimits.map((s) => [relKey(s.file), s]));
    const tolerances = new Map(baseline.documentedTolerances.map((t) => [relKey(t.file), t]));
    const files = await collectCsFiles(root, baseline.scannedFolders, baseline.ignoreSegments);
    const today = new Date().toISOString().slice(0, 10);

    const entries = [];
    for (const rel of files) {
      const text = await fs.readFile(path.join(root, rel), 'utf8');
      const lines = countLines(text);
      const strictEntry = strict.get(rel);
      const limit = strictEntry ? strictEntry.maxLines : baseline.maxLinesPerFile;
      const tolerance = tolerances.get(rel);

      let status = 'ok';
      if (lines > limit) {
        if (!tolerance) {
          status = 'violation';
        } else if (lines > tolerance.lines) {
          status = 'violation-grown';
        } else if (tolerance.reviewBy && tolerance.reviewBy < today) {
          status = 'violation-expired';
        } else {
          status = 'tolerance';
        }
      } else if (tolerance) {
        status = 'resolved';
      }

      if (status === 'ok' && !includeOk) {
        continue;
      }

      entries.push({
        file: rel,
        lines,
        limit,
        methods: countMethods(text),
        status,
        tolerance,
        label: strictEntry?.label ?? null,
      });
    }

    // A strict-limit file that no longer exists is config drift and must stay visible.
    for (const [rel, entry] of strict) {
      if (!files.includes(rel)) {
        entries.push({
          file: rel,
          lines: null,
          limit: entry.maxLines,
          methods: null,
          status: 'missing',
          label: entry.label ?? null,
        });
      }
    }

    const order = ['violation', 'violation-grown', 'violation-expired', 'missing', 'resolved', 'tolerance', 'ok'];
    entries.sort(
      (a, b) => order.indexOf(a.status) - order.indexOf(b.status) || (b.lines ?? 0) - (a.lines ?? 0)
    );

    return {
      entries,
      scanned: files.length,
      violations: entries.filter((e) => e.status.startsWith('violation')).length,
      tolerances: entries.filter((e) => e.status === 'tolerance').length,
      resolved: entries.filter((e) => e.status === 'resolved').length,
      baselineMissing: Boolean(baseline.missing),
      baselineParseError: baseline.parseError ?? null,
    };
  }

  async function architectureReport(includeOk = false) {
    const result = await architectureResult(includeOk);
    const lines = [];

    if (result.baselineMissing) {
      lines.push(`WARN ${BASELINE_FILE} not found - using built-in defaults.`);
    }
    if (result.baselineParseError) {
      lines.push(`WARN ${BASELINE_FILE} could not be parsed: ${result.baselineParseError}`);
    }

    for (const e of result.entries) {
      const size = e.lines === null ? 'missing' : `${e.lines} lines`;
      switch (e.status) {
        case 'violation':
          lines.push(
            `VIOLATION ${e.file}: ${size} (limit ${e.limit}) | ~${e.methods} methods` +
              (e.label ? ` - ${e.label}` : '')
          );
          break;
        case 'violation-grown':
          lines.push(
            `VIOLATION ${e.file}: ${size} - grew past its documented tolerance of ` +
              `${e.tolerance.lines} lines (limit ${e.limit}). Extract code or raise the tolerance deliberately.`
          );
          break;
        case 'violation-expired':
          lines.push(
            `VIOLATION ${e.file}: ${size} - documented tolerance expired ${e.tolerance.reviewBy}. ` +
              'Review and split, or renew the tolerance with a new reason.'
          );
          break;
        case 'missing':
          lines.push(`? ${e.file} (missing) - declared in ${BASELINE_FILE}`);
          break;
        case 'resolved':
          lines.push(
            `resolved ${e.file}: ${size} (limit ${e.limit}) - tolerance no longer needed, ` +
              `remove it from ${BASELINE_FILE}`
          );
          break;
        case 'tolerance':
          lines.push(
            `tolerance ${e.file}: ${size} / ${e.tolerance.lines} (limit ${e.limit}, review by ` +
              `${e.tolerance.reviewBy ?? 'n/a'}) - may not grow`
          );
          break;
        default:
          lines.push(`ok ${e.file}: ${size} (limit ${e.limit}) | ~${e.methods} methods`);
      }
    }

    lines.push('');
    lines.push(
      `architecture: ${result.scanned} files scanned | ${result.violations} violation(s) | ` +
        `${result.tolerances} documented tolerance(s) | ${result.resolved} resolved`
    );
    if (result.violations === 0) {
      lines.push('No new architecture violations.');
    }
    return lines.join('\n');
  }

  // ---- Localization completeness check ----
  // Verifies that ALL keys in the "en" dictionary also exist in "da" (and vice versa).
  async function localizationReport() {
    const fullPath = path.join(root, 'Helpers', 'Settings', 'LocalizationHelper.cs');
    if (!(await fileExists(fullPath))) {
      return 'LocalizationHelper.cs not found.';
    }

    const text = await fs.readFile(fullPath, 'utf8');
    const enStart = text.indexOf('["en"] = new()');
    const daStart = text.indexOf('["da"] = new()');
    if (enStart === -1 || daStart === -1) {
      return 'Could not locate "en" or "da" dictionary blocks in LocalizationHelper.cs.';
    }

    const enBlock = text.slice(enStart, daStart);
    const daBlock = text.slice(daStart);

    const keyPattern = /\["([^"]+)"\]\s*=/g;
    const enKeys = new Set();
    const daKeys = new Set();
    let match;
    while ((match = keyPattern.exec(enBlock)) !== null) {
      enKeys.add(match[1]);
    }
    while ((match = keyPattern.exec(daBlock)) !== null) {
      daKeys.add(match[1]);
    }

    const missingInDa = [...enKeys].filter((k) => !daKeys.has(k) && k !== 'en' && k !== 'da');
    const missingInEn = [...daKeys].filter((k) => !enKeys.has(k) && k !== 'en' && k !== 'da');

    const lines = [];
    lines.push(`en keys: ${enKeys.size} | da keys: ${daKeys.size}`);
    if (missingInDa.length === 0 && missingInEn.length === 0) {
      lines.push('All localization keys are synchronized between en and da.');
    } else {
      if (missingInDa.length > 0) {
        lines.push(`Keys in en but MISSING in da (${missingInDa.length}): ${missingInDa.join(', ')}`);
      }
      if (missingInEn.length > 0) {
        lines.push(`Keys in da but MISSING in en (${missingInEn.length}): ${missingInEn.join(', ')}`);
      }
    }
    return lines.join('\n');
  }

  // ---- XAML hardcoded Danish check (informational) ----
  // Scans XAML files for hardcoded Danish text (Text="...æøå...") that should be localized.
  // Reported as a warning only: the project has documented pre-existing lines.
  async function xamlDanishReport() {
    const xamlDirs = ['Views', 'Controls'];
    const results = [];

    async function scanDir(dirPath) {
      const fullDir = path.join(root, dirPath);
      let entries;
      try {
        entries = await fs.readdir(fullDir, { withFileTypes: true, recursive: true });
      } catch {
        return;
      }
      for (const entry of entries) {
        if (!entry.isFile() || !entry.name.toLowerCase().endsWith('.xaml')) {
          continue;
        }
        const filePath = path.join(entry.parentPath || fullDir, entry.name);
        const text = await fs.readFile(filePath, 'utf8');
        const lines = text.split(/\r?\n/);
        for (let i = 0; i < lines.length; i++) {
          const line = lines[i];
          const danishMatch = line.match(/Text="([^"]*[æøåÆØÅ][^"]*)"/);
          if (danishMatch && !line.includes('{Binding')) {
            results.push(`${relKey(path.relative(root, filePath))}:${i + 1}: ${line.trim()}`);
          }
        }
      }
    }

    for (const dir of xamlDirs) {
      await scanDir(dir);
    }

    if (results.length === 0) {
      return 'No hardcoded Danish text found in XAML files.';
    }
    return (
      `Hardcoded Danish text in XAML (${results.length} lines, warning only) - ` +
      `replace with localized bindings:\n${results.join('\n')}`
    );
  }

  // ---- Version consistency check ----
  // Reads the app version from AssemblyInfo.cs and README.md and reports mismatches.
  async function versionReport() {
    const versionFiles = [
      { path: 'AssemblyInfo.cs', label: 'AssemblyInfo.cs', pattern: /AssemblyInformationalVersion\("([^"]+)"\)/ },
      { path: 'README.md', label: 'README.md', pattern: /Current version:\s*`([^`]+)`/ },
    ];

    const results = [];
    for (const f of versionFiles) {
      const fullPath = path.join(root, f.path);
      if (!(await fileExists(fullPath))) {
        results.push({ label: f.label, status: 'missing', version: null });
        continue;
      }
      const text = await fs.readFile(fullPath, 'utf8');
      const match = text.match(f.pattern);
      results.push({
        label: f.label,
        status: match ? 'ok' : 'no-version-found',
        version: match ? match[1] : null,
      });
    }

    const distinct = [...new Set(results.filter((r) => r.version).map((r) => r.version))];
    const lines = [];
    for (const r of results) {
      if (r.status === 'missing') {
        lines.push(`? ${r.label} (missing)`);
      } else if (r.status === 'no-version-found') {
        lines.push(`WARN ${r.label}: version string not found`);
      } else {
        lines.push(`ok ${r.label}: ${r.version}`);
      }
    }

    if (distinct.length <= 1 && results.every((r) => r.status !== 'no-version-found')) {
      lines.push('Version is consistent across all checked files.');
    } else {
      lines.push('');
      lines.push('Version mismatch or missing version string! Fix before release.');
    }
    return lines.join('\n');
  }

  // ---- Aggregate report ----
  async function runAllChecks() {
    const parts = [];
    parts.push('=== Architecture rules ===');
    parts.push(await architectureReport(false));
    parts.push('');
    parts.push('=== Version consistency ===');
    parts.push(await versionReport());
    parts.push('');
    parts.push('=== Localization completeness ===');
    parts.push(await localizationReport());
    parts.push('');
    parts.push('=== Git security ===');
    parts.push(await gitSecurityReport());
    parts.push('');
    parts.push('=== XAML hardcoded Danish (warning only) ===');
    parts.push(await xamlDanishReport());
    return parts.join('\n');
  }

  // ---- Git security check ----
  // Scans tracked files for secrets (.pfx, .key, .pem, .env).
  async function gitSecurityReport() {
    const { exec } = await import('node:child_process');
    return new Promise((resolve) => {
      exec('git ls-files', { cwd: root }, (err, stdout) => {
        if (err) {
          resolve(`Git security check failed: ${err.message}`);
          return;
        }
        const files = stdout.split(/\r?\n/).filter(Boolean);
        const dangerous = files.filter(
          (f) => /\.(pfx|key|pem)$/i.test(f) || /\.env(\..*)?$/i.test(f)
        );
        if (dangerous.length === 0) {
          resolve('No staged secrets found (pfx/key/pem/env).');
        } else {
          resolve(
            `DANGER - staged secrets found (${dangerous.length}):\n${dangerous.join('\n')}\n` +
              'Remove these files from git tracking immediately.'
          );
        }
      });
    });
  }

  return {
    architectureResult,
    architectureReport,
    localizationReport,
    gitSecurityReport,
    xamlDanishReport,
    versionReport,
    runAllChecks,
  };
}
