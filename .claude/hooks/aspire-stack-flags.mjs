// A PreToolUse hook. Exit code 2 refuses the Bash command and gives stderr to the agent.
// It refuses an Aspire CLI command that can reach the stack of another checkout: a command that selects an AppHost with
// no --apphost, and a start or run in a git worktree with no --isolated. A guard against a habit, not a security boundary.
import { execFileSync } from 'node:child_process'
import { readFileSync } from 'node:fs'

import { commandSegments } from './command-segments.mjs'

// The commands that select an AppHost. ps, ls, new, init, doctor, update, and the tool commands select none. AGENTS.md
// tells agents to run `aspire update`.
const selectsAppHost = new Set([
  'add', 'deploy', 'describe', 'destroy', 'do', 'export', 'integration', 'logs', 'mcp', 'otel', 'publish', 'resource',
  'restore', 'run', 'secret', 'start', 'stop', 'terminal', 'wait',
])
const helpFlags = ['--help', '-h', '-?']
const prefixes = new Set(['time', 'env', 'exec', 'nohup', 'command', 'then', 'do', 'else', '!', '{'])

// The arguments of an Aspire CLI call, up to a `--` that starts the arguments of the AppHost.
function aspireArguments(segment) {
  const words = segment.trim().split(/\s+/)
  let i = 0
  while (i < words.length && (/^\w+=/.test(words[i]) || prefixes.has(words[i]))) i++
  const name = words[i]?.split('/').at(-1)
  if (name === 'dotnet' && words[i + 1] === 'aspire') i += 2
  else if (name === 'dotnet' && words[i + 1] === 'tool' && words[i + 2] === 'run' && words[i + 3] === 'aspire') i += 4
  else if (name === 'aspire') i += 1
  else return undefined
  const rest = words.slice(i)
  return rest.includes('--') ? rest.slice(0, rest.indexOf('--')) : rest
}

function hasFlag(args, flag) {
  return args.some((arg) => arg === flag || arg.startsWith(`${flag}=`))
}

function inWorktree(cwd) {
  try {
    const [gitDir, commonDir] = execFileSync('git', ['rev-parse', '--path-format=absolute', '--git-dir', '--git-common-dir'], {
      cwd,
      encoding: 'utf8',
      stdio: ['ignore', 'pipe', 'ignore'],
    }).trim().split('\n')
    return gitDir !== commonDir
  } catch {
    return false
  }
}

function refusal(command, cwd) {
  for (const segment of commandSegments(command)) {
    const args = aspireArguments(segment)
    if (!args || helpFlags.some((flag) => args.includes(flag))) continue
    const subcommand = args.find((arg) => !arg.startsWith('-'))
    if (!selectsAppHost.has(subcommand)) continue
    if (!hasFlag(args, '--apphost'))
      return `Add --apphost FullstackTemplate.AppHost and run the command from the root of your checkout.
Without it, the Aspire CLI picks an AppHost under the current directory, and the worktrees under .claude/worktrees/ hold more than one.`
    if ((subcommand === 'start' || subcommand === 'run') && !hasFlag(args, '--isolated') && inWorktree(cwd))
      return `This checkout is a git worktree. Add --isolated: dotnet aspire start --isolated --non-interactive --apphost FullstackTemplate.AppHost
Without it, the stack takes the fixed ports of the port table, which the stack of another checkout can hold.`
  }
}

const input = JSON.parse(readFileSync(0, 'utf8'))
const message = refusal(input.tool_input.command, input.cwd ?? process.cwd())
if (message) {
  console.error(message)
  process.exit(2)
}
