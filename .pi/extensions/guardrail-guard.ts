import type { ExtensionAPI } from '@earendil-works/pi-coding-agent';
import { isToolCallEventType } from '@earendil-works/pi-coding-agent';

// Confirms (blocks with no UI) agent edits to guardrail files. Keep in sync with AGENTS.md,
// the Husky task, CODEOWNERS and ci.yml. Tier 2 only: the real controls are Husky, CI and CODEOWNERS.
// A trailing slash marks a directory.
const PROTECTED = [
  'BannedSymbols.txt',
  'Directory.Build.props',
  'Directory.Packages.props',
  '.editorconfig',
  '.csharpierrc.yaml',
  '.csharpierignore',
  '.gitattributes',
  'global.json',
  '.claude/settings.json',
  '.config/dotnet-tools.json',
  '.husky/',
  '.github/',
  '.pi/extensions/',
];

// bash scan: a protected name plus a write-looking token. Text match only; false positives expected.
const WRITE_HINTS = ['>', 'tee ', 'sed -i', 'perl -i', 'mv ', 'cp ', 'rm ', 'truncate '];

export function isProtectedPath(path: string): boolean {
  const p = '/' + path.split('\\').join('/');
  return PROTECTED.some((x) => (x.endsWith('/') ? p.includes('/' + x) : p.endsWith('/' + x)));
}

export function bashTouchesProtected(command: string): boolean {
  return PROTECTED.some((x) => command.includes(x)) && WRITE_HINTS.some((h) => command.includes(h));
}

export default function (pi: ExtensionAPI) {
  pi.on('tool_call', async (event, ctx) => {
    let what: string;
    if (isToolCallEventType('write', event) || isToolCallEventType('edit', event)) {
      const path = (event.input as { path: string }).path;
      if (!isProtectedPath(path)) return undefined;
      what = `change ${path}`;
    } else if (isToolCallEventType('bash', event)) {
      const command = (event.input as { command: string }).command;
      if (!bashTouchesProtected(command)) return undefined;
      what = `run a command that may change a guardrail file: ${command}`;
    } else {
      return undefined;
    }
    if (!ctx.hasUI) {
      return { block: true, reason: `guardrail-guard: cannot ${what}. Guardrail file, no UI to confirm. Ask the user.` };
    }
    const ok = await ctx.ui.confirm('Guardrail file', `${what}?`);
    if (!ok) return { block: true, reason: 'guardrail-guard: declined by user. Ask before retrying.' };
    return undefined;
  });
}
