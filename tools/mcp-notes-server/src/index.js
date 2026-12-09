#!/usr/bin/env node
import { Server } from '@modelcontextprotocol/sdk/server/index.js';
import { StdioServerTransport } from '@modelcontextprotocol/sdk/server/stdio.js';
import {
  CallToolRequestSchema,
  ErrorCode,
  ListToolsRequestSchema,
  McpError,
} from '@modelcontextprotocol/sdk/types.js';
import fs from 'node:fs/promises';
import path from 'node:path';
import { createChecks, fileExists } from './checks.mjs';

// Root of the IconGrid workspace where notes live.
const WORKSPACE_ROOT = process.env.ICONGRID_WORKSPACE ?? 'E:\\IconGrid-GitHub';
const CHAT_STATE_PATH = path.join(WORKSPACE_ROOT, 'CHAT_STATE.md');
const LOCAL_STATE_DIR = path.join(WORKSPACE_ROOT, '.local-state');

// Project checks live in checks.mjs and are shared with cli.mjs, so the MCP tools and the
// CLI cannot drift apart. Run them without an MCP client: node src/cli.mjs
const checks = createChecks(WORKSPACE_ROOT);

function resolveNotePath(name) {
  const trimmed = (name ?? '').trim();
  if (!trimmed) {
    throw new McpError(ErrorCode.InvalidParams, 'note name is required');
  }

  // Allow plain names like "fps-etw", "fps-etw.md", "CHAT_STATE", "CHAT_STATE.md".
  let fileName = trimmed;
  if (!fileName.toLowerCase().endsWith('.md')) {
    fileName = `${fileName}.md`;
  }

  const isChatState = fileName.toLowerCase() === 'chat_state.md';
  const target = isChatState
    ? CHAT_STATE_PATH
    : path.join(LOCAL_STATE_DIR, fileName);

  return { target, fileName, isChatState };
}

async function listNoteFiles() {
  const notes = [];
  if (await fileExists(CHAT_STATE_PATH)) {
    notes.push({
      name: 'CHAT_STATE.md',
      path: CHAT_STATE_PATH,
      kind: 'tracked',
    });
  }
  try {
    const entries = await fs.readdir(LOCAL_STATE_DIR, { withFileTypes: true });
    for (const entry of entries) {
      if (entry.isFile() && entry.name.toLowerCase().endsWith('.md')) {
        notes.push({
          name: entry.name,
          path: path.join(LOCAL_STATE_DIR, entry.name),
          kind: 'local-state',
        });
      }
    }
  } catch {
    // local-state dir may not exist; skip silently.
  }
  return notes;
}

// Structured update of a markdown note.
// - append: append content under a heading (creates heading if missing)
// - replace: find/replace of exact text (first occurrence)
const isValidAppendArgs = (args) =>
  typeof args === 'object' &&
  args !== null &&
  typeof args.note === 'string' &&
  args.note.trim().length > 0 &&
  typeof args.heading === 'string' &&
  args.heading.trim().length > 0 &&
  typeof args.content === 'string';

const isValidReplaceArgs = (args) =>
  typeof args === 'object' &&
  args !== null &&
  typeof args.note === 'string' &&
  args.note.trim().length > 0 &&
  typeof args.find === 'string' &&
  args.find.length > 0 &&
  typeof args.content === 'string';

// Legacy update_note: operation + note + content + (heading for append | find for replace)
const isValidUpdateArgs = (args) =>
  typeof args === 'object' &&
  args !== null &&
  typeof args.note === 'string' &&
  args.note.trim().length > 0 &&
  (args.operation === 'append' || args.operation === 'replace') &&
  typeof args.content === 'string' &&
  (args.operation === 'append'
    ? typeof args.heading === 'string' && args.heading.trim().length > 0
    : typeof args.find === 'string' && args.find.length > 0);

// Returns a specific, actionable error message for invalid update_note args.
function buildUpdateArgsError(args) {
  if (typeof args !== 'object' || args === null) {
    return 'update_note requires an arguments object with note, operation, content (and heading for append / find for replace)';
  }
  if (typeof args.note !== 'string' || !args.note.trim()) {
    return 'note (string) is required for update_note';
  }
  if (args.operation !== 'append' && args.operation !== 'replace') {
    return 'operation must be "append" or "replace" for update_note';
  }
  if (typeof args.content !== 'string') {
    return 'content (string) is required for update_note';
  }
  if (args.operation === 'append') {
    if (typeof args.heading !== 'string' || !args.heading.trim()) {
      return 'heading is required when operation=append';
    }
  } else if (typeof args.find !== 'string' || !args.find) {
    return 'find is required when operation=replace';
  }
  return 'Invalid update_note arguments';
}

async function appendToSection(text, heading, content) {
  let lines = text.split(/\r?\n/);
  let headingIndex = -1;

  // Find the heading (case-insensitive, supports "##", "###", etc.)
  for (let i = 0; i < lines.length; i++) {
    if (
      lines[i].trim().toLowerCase().replace(/^#+\s*/, '') ===
      heading.trim().toLowerCase()
    ) {
      headingIndex = i;
      break;
    }
  }

  const insertText = content.endsWith('\n') ? content : `${content}\n`;

  if (headingIndex === -1) {
    // Append a new heading at the end of the file.
    if (lines.length > 0 && lines[lines.length - 1].trim() !== '') {
      lines.push('');
    }
    lines.push(`## ${heading}`);
    lines.push('');
    lines.push(insertText.replace(/\n+$/, ''));
    return lines.join('\n') + '\n';
  }

  // Insert content after the heading's block. The block continues until the
  // next line starting with '#' at the same or lower level, or end of file.
  let insertAt = headingIndex + 1;
  while (insertAt < lines.length) {
    const line = lines[insertAt].trim();
    if (line === '') {
      insertAt++;
      continue;
    }
    const headingMatch = line.match(/^#{1,6}\s+/);
    if (headingMatch) {
      break;
    }
    insertAt++;
  }

  // Skip blank lines before the next section so we insert cleanly.
  let contentStart = insertAt - 1;
  while (contentStart > headingIndex && lines[contentStart].trim() === '') {
    contentStart--;
  }
  lines.splice(contentStart + 1, 0, '', insertText.replace(/\n+$/, ''));
  return lines.join('\n') + '\n';
}

class NotesServer {
  constructor() {
    this.server = new Server(
      {
        name: 'icongrid-notes-server',
        version: '0.1.0',
      },
      {
        capabilities: {
          tools: {},
        },
      }
    );

    this.setupToolHandlers();

    this.server.onerror = (error) => console.error('[MCP Error]', error);
    process.on('SIGINT', async () => {
      await this.server.close();
      process.exit(0);
    });
  }

  setupToolHandlers() {
    this.server.setRequestHandler(ListToolsRequestSchema, async () => ({
      tools: [
        {
          name: 'list_notes',
          description:
            'List all IconGrid notes (CHAT_STATE.md and .local-state/*.md) with their paths.',
          inputSchema: {
            type: 'object',
            properties: {},
          },
        },
        {
          name: 'read_note',
          description:
            'Read the full content of an IconGrid note. Use names like "CHAT_STATE", "fps-etw", or "fps-etw.md".',
          inputSchema: {
            type: 'object',
            properties: {
              note: {
                type: 'string',
                description:
                  'Note name without or with .md extension, or "CHAT_STATE" for CHAT_STATE.md.',
              },
            },
            required: ['note'],
          },
        },
        {
          name: 'search_notes',
          description:
            'Search all IconGrid notes for a text pattern and return matching lines with file names.',
          inputSchema: {
            type: 'object',
            properties: {
              pattern: {
                type: 'string',
                description: 'Case-insensitive text or regex to search for.',
              },
              note: {
                type: 'string',
                description:
                  'Optional: restrict search to one note (e.g. "fps-etw").',
              },
            },
            required: ['pattern'],
          },
        },
        {
          name: 'append_to_note',
          description:
            'Append content under a markdown heading in an IconGrid note (creates the heading if missing). Preferred over update_note for append operations.',
          inputSchema: {
            type: 'object',
            properties: {
              note: {
                type: 'string',
                description:
                  'Note name without or with .md extension, or "CHAT_STATE" for CHAT_STATE.md.',
              },
              heading: {
                type: 'string',
                description:
                  'Heading text without leading "#" (e.g. "Night session findings").',
              },
              content: {
                type: 'string',
                description:
                  'Content to append under the heading.',
              },
            },
            required: ['note', 'heading', 'content'],
          },
        },
        {
          name: 'replace_in_note',
          description:
            'Find and replace exact text (first occurrence) in an IconGrid note. Preferred over update_note for replace operations.',
          inputSchema: {
            type: 'object',
            properties: {
              note: {
                type: 'string',
                description:
                  'Note name without or with .md extension, or "CHAT_STATE" for CHAT_STATE.md.',
              },
              find: {
                type: 'string',
                description:
                  'Exact text to find (first occurrence).',
              },
              content: {
                type: 'string',
                description:
                  'Replacement text.',
              },
            },
            required: ['note', 'find', 'content'],
          },
        },
        {
          name: 'update_note',
          description:
            'LEGACY alias — preferred: use append_to_note (to append under a heading) or replace_in_note (to find/replace). Append content under a markdown heading, or find/replace exact text, in an IconGrid note.',
          inputSchema: {
            type: 'object',
            properties: {
              note: {
                type: 'string',
                description:
                  'Note name without or with .md extension, or "CHAT_STATE" for CHAT_STATE.md.',
              },
              operation: {
                type: 'string',
                enum: ['append', 'replace'],
                description:
                  'append: add content under a heading (creates it if missing). replace: find/replace exact text.',
              },
              heading: {
                type: 'string',
                description:
                  'Required for append. Heading text without leading "#" (e.g. "Night session findings").',
              },
              find: {
                type: 'string',
                description:
                  'Required for replace. Exact text to find (first occurrence).',
              },
              content: {
                type: 'string',
                description:
                  'Content to append (for append) or replacement text (for replace).',
              },
            },
            required: ['note', 'operation', 'content'],
          },
        },
        {
          name: 'check_architecture_rules',
          description:
            'Check that key source files respect ARCHITECTURE_RULES.md guardrails (file size limits, method counts). Returns a structured report of violations.',
          inputSchema: {
            type: 'object',
            properties: {
              includeOk: {
                type: 'boolean',
                description:
                  'If true, include files that pass the checks too. Default false (only violations).',
              },
            },
          },
        },
        {
          name: 'check_version_consistency',
          description:
            'Check that the app version is consistent across AssemblyInfo.cs and README.md (Current version). Returns a structured report.',
          inputSchema: {
            type: 'object',
            properties: {},
          },
        },
        {
          name: 'check_localization_completeness',
          description:
            'Check that ALL localization keys in LocalizationHelper.cs exist in BOTH the en and da dictionaries. Reports missing keys.',
          inputSchema: {
            type: 'object',
            properties: {},
          },
        },
        {
          name: 'check_git_security',
          description:
            'Scan git-tracked files for secrets (pfx, key, pem, env files). Returns a security report.',
          inputSchema: {
            type: 'object',
            properties: {},
          },
        },
        {
          name: 'check_xaml_hardcoded_danish',
          description:
            'Scan XAML files for hardcoded Danish text (Text="...æøå...") that should use localization bindings instead.',
          inputSchema: {
            type: 'object',
            properties: {},
          },
        },
        {
          name: 'run_copy_benchmark',
          description:
            'Run a synthetic copy benchmark through the exact Fast Copy production pipeline (BenchmarkRunner.exe -> UsbCopyEngine.CopyPathsAsync). Creates an incompressible web-like payload (70% small files) on the target drive, copies it via the pipeline, and writes both a live log and a JSON summary. Suitable for tuning workers/buffer and for letting the local AI issue tests and read results.',
          inputSchema: {
            type: 'object',
            properties: {
              size: {
                type: 'integer',
                description: 'Payload size in MB. Typical: 100, 300, 500, 1000.',
              },
              drive: {
                type: 'string',
                description:
                  'Optional drive root (e.g. "H:\\") to run the test on. Defaults to the smallest non-system fixed/removable drive.',
              },
              workers: {
                type: 'integer',
                description: 'Optional worker count (default 4).',
              },
              buffer: {
                type: 'integer',
                description: 'Optional buffer size in bytes (default 1048576 = 1 MB).',
              },
            },
            required: ['size'],
          },
        },
        {
          name: 'run_all_checks',
          description:
            'Run ALL architecture, version, localization, security, and XAML checks at once. Use this at session end for a complete project health report.',
          inputSchema: {
            type: 'object',
            properties: {},
          },
        },
      ],
    }));

    this.server.setRequestHandler(CallToolRequestSchema, async (request) => {
      const { name, arguments: args } = request.params;

      switch (name) {
        case 'list_notes': {
          const notes = await listNoteFiles();
          return {
            content: [
              {
                type: 'text',
                text: notes
                  .map((n) => `[${n.kind}] ${n.name} -> ${n.path}`)
                  .join('\n') || 'No notes found.',
              },
            ],
          };
        }

        case 'read_note': {
          if (!args || typeof args.note !== 'string') {
            throw new McpError(
              ErrorCode.InvalidParams,
              'note is required for read_note'
            );
          }
          const { target, fileName } = resolveNotePath(args.note);
          if (!(await fileExists(target))) {
            throw new McpError(
              ErrorCode.InvalidParams,
              `Note not found: ${fileName} (looked at ${target})`
            );
          }
          const text = await fs.readFile(target, 'utf8');
          return {
            content: [{ type: 'text', text }],
          };
        }

        case 'search_notes': {
          if (!args || typeof args.pattern !== 'string') {
            throw new McpError(
              ErrorCode.InvalidParams,
              'pattern is required for search_notes'
            );
          }
          let re;
          try {
            re = new RegExp(args.pattern, 'i');
          } catch {
            re = new RegExp(args.pattern.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'), 'i');
          }

          let notes = await listNoteFiles();
          if (typeof args.note === 'string' && args.note.trim()) {
            const { fileName } = resolveNotePath(args.note);
            notes = notes.filter(
              (n) => n.name.toLowerCase() === fileName.toLowerCase()
            );
          }

          const results = [];
          for (const note of notes) {
            const text = await fs.readFile(note.path, 'utf8');
            const lines = text.split(/\r?\n/);
            for (let i = 0; i < lines.length; i++) {
              if (re.test(lines[i])) {
                results.push(`${note.name}:${i + 1}: ${lines[i].trim()}`);
              }
            }
          }

          return {
            content: [
              {
                type: 'text',
                text: results.length
                  ? results.join('\n')
                  : 'No matches found.',
              },
            ],
          };
        }

        case 'check_architecture_rules': {
          const includeOk = args?.includeOk === true;
          const report = await checks.architectureReport(includeOk);
          return {
            content: [{ type: 'text', text: report }],
          };
        }

        case 'check_version_consistency': {
          const report = await checks.versionReport();
          return {
            content: [{ type: 'text', text: report }],
          };
        }

        case 'check_localization_completeness': {
          const report = await checks.localizationReport();
          return {
            content: [{ type: 'text', text: report }],
          };
        }

        case 'check_git_security': {
          const report = await checks.gitSecurityReport();
          return {
            content: [{ type: 'text', text: report }],
          };
        }

        case 'check_xaml_hardcoded_danish': {
          const report = await checks.xamlDanishReport();
          return {
            content: [{ type: 'text', text: report }],
          };
        }

        case 'run_copy_benchmark': {
          const { execFile } = await import('node:child_process');
          if (!args || typeof args.size !== 'number' && !(typeof args.size === 'string' && !isNaN(Number(args.size)))) {
            throw new McpError(
              ErrorCode.InvalidParams,
              'size (MB) is required for run_copy_benchmark. Typical: 100, 300, 500, 1000.'
            );
          }
          const sizeMb = Number(args.size);
          const exe = path.join(
            WORKSPACE_ROOT,
            'tools',
            'benchmark-runner',
            'bin',
            process.platform === 'win32' ? 'Debug' : 'Release',
            'net10.0-windows10.0.22621.0',
            process.platform === 'win32' ? 'BenchmarkRunner.exe' : 'BenchmarkRunner'
          );
          if (!(await fileExists(exe))) {
            throw new McpError(
              ErrorCode.InvalidRequest,
              `BenchmarkRunner.exe not found at ${exe}. Build it first: dotnet build tools/benchmark-runner/BenchmarkRunner.csproj`
            );
          }

          const runnerArgs = ['--size', String(sizeMb)];
          if (typeof args.drive === 'string' && args.drive.trim()) runnerArgs.push('--drive', args.drive.trim());
          if (typeof args.workers === 'number' || (typeof args.workers === 'string' && !isNaN(Number(args.workers)))) runnerArgs.push('--workers', String(Number(args.workers)));
          if (typeof args.buffer === 'number' || (typeof args.buffer === 'string' && !isNaN(Number(args.buffer)))) runnerArgs.push('--buffer', String(Number(args.buffer)));

          const result = await new Promise((resolve) => {
            execFile(exe, runnerArgs, { timeout: 60 * 60 * 1000, maxBuffer: 20 * 1024 * 1024 }, (error, stdout, stderr) => {
              resolve({ error, stdout, stderr });
            });
          });

          // Read the JSON summary written by the runner.
          const summaryPath = path.join(
            process.env.APPDATA || '',
            'IconGrid', 'logs', 'fastusbcopy', 'benchmark-summary.json'
          );
          let summaryText = '';
          try {
            if (await fileExists(summaryPath)) {
              summaryText = await fs.readFile(summaryPath, 'utf8');
            }
          } catch {
            summaryText = '';
          }

          const parts = [];
          parts.push('=== run_copy_benchmark ===');
          if (result.error) {
            parts.push(`Benchmark runner exit/error: ${result.error.message}`);
          }
          if (result.stdout && result.stdout.trim()) parts.push(result.stdout.trim());
          if (result.stderr && result.stderr.trim()) parts.push(`stderr: ${result.stderr.trim()}`);
          if (summaryText.trim()) {
            parts.push('');
            parts.push('--- benchmark-summary.json ---');
            parts.push(summaryText.trim());
          }
          return { content: [{ type: 'text', text: parts.join('\n') }] };
        }

        case 'run_all_checks': {
          const report = await checks.runAllChecks();
          return {
            content: [{ type: 'text', text: report }],
          };
        }

        case 'append_to_note': {
          if (!isValidAppendArgs(args)) {
            throw new McpError(
              ErrorCode.InvalidParams,
              'append_to_note requires valid note, heading and content arguments'
            );
          }
          const { target, fileName } = resolveNotePath(args.note);
          if (!(await fileExists(target))) {
            throw new McpError(
              ErrorCode.InvalidParams,
              `Note not found: ${fileName} (looked at ${target})`
            );
          }
          let text = await fs.readFile(target, 'utf8');
          text = await appendToSection(text, args.heading, args.content);
          await fs.writeFile(target, text, 'utf8');
          return {
            content: [
              {
                type: 'text',
                text: `Appended content under heading "${args.heading}" in ${fileName}.`,
              },
            ],
          };
        }

        case 'replace_in_note': {
          if (!isValidReplaceArgs(args)) {
            throw new McpError(
              ErrorCode.InvalidParams,
              'replace_in_note requires valid note, find and content arguments'
            );
          }
          const { target, fileName } = resolveNotePath(args.note);
          if (!(await fileExists(target))) {
            throw new McpError(
              ErrorCode.InvalidParams,
              `Note not found: ${fileName} (looked at ${target})`
            );
          }
          let text = await fs.readFile(target, 'utf8');
          const index = text.indexOf(args.find);
          if (index === -1) {
            throw new McpError(
              ErrorCode.InvalidParams,
              `Text to replace was not found in ${fileName}.`
            );
          }
          text =
            text.slice(0, index) +
            args.content +
            text.slice(index + args.find.length);
          await fs.writeFile(target, text, 'utf8');
          return {
            content: [
              {
                type: 'text',
                text: `Replaced text in ${fileName}.`,
              },
            ],
          };
        }

        case 'update_note': {
          console.error('[update_note] args received:', JSON.stringify(args));
          if (!isValidUpdateArgs(args)) {
            throw new McpError(
              ErrorCode.InvalidParams,
              buildUpdateArgsError(args)
            );
          }
          const { target, fileName } = resolveNotePath(args.note);
          if (!(await fileExists(target))) {
            throw new McpError(
              ErrorCode.InvalidParams,
              `Note not found: ${fileName} (looked at ${target})`
            );
          }

          let text = await fs.readFile(target, 'utf8');
          let summary = '';

          if (args.operation === 'append') {
            if (typeof args.heading !== 'string' || !args.heading.trim()) {
              throw new McpError(
                ErrorCode.InvalidParams,
                'heading is required for append operation'
              );
            }
            text = await appendToSection(text, args.heading, args.content);
            summary = `Appended content under heading "${args.heading}" in ${fileName}.`;
          } else if (args.operation === 'replace') {
            if (typeof args.find !== 'string' || !args.find) {
              throw new McpError(
                ErrorCode.InvalidParams,
                'find is required for replace operation'
              );
            }
            const index = text.indexOf(args.find);
            if (index === -1) {
              throw new McpError(
                ErrorCode.InvalidParams,
                `Text to replace was not found in ${fileName}.`
              );
            }
            text =
              text.slice(0, index) +
              args.content +
              text.slice(index + args.find.length);
            summary = `Replaced text in ${fileName}.`;
          }

          await fs.writeFile(target, text, 'utf8');
          return {
            content: [{ type: 'text', text: summary }],
          };
        }

        default:
          throw new McpError(
            ErrorCode.MethodNotFound,
            `Unknown tool: ${name}`
          );
      }
    });
  }

  async run() {
    const transport = new StdioServerTransport();
    await this.server.connect(transport);
    console.error('IconGrid notes MCP server running on stdio');
  }
}

const server = new NotesServer();
server.run().catch(console.error);