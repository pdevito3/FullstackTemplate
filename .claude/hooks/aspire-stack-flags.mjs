// A PreToolUse hook. Exit code 2 refuses the Bash command and gives stderr to the agent.
// It refuses an Aspire CLI command that can reach the stack of another checkout: a command that selects an AppHost with
// no --apphost, and a start or run in a git worktree with no --isolated. A guard against a habit, not a security boundary:
// it reads each command of the line after its wrappers, but `sh -c '...'`, `eval`, and an alias go through.
import { execFileSync } from 'node:child_process'
import { existsSync, readFileSync, statSync } from 'node:fs'
import { homedir } from 'node:os'
import { dirname, resolve } from 'node:path'

import { commandSegments } from './command-segments.mjs'

// The commands that select an AppHost. ps, ls, new, init, doctor, update, and the tool commands select none. AGENTS.md
// tells agents to run `aspire update`.
const selectsAppHost = new Set([
  'add', 'deploy', 'describe', 'destroy', 'do', 'export', 'integration', 'logs', 'mcp', 'otel', 'publish', 'resource',
  'restore', 'run', 'secret', 'start', 'stop', 'terminal', 'wait',
])
const helpFlags = ['--help', '-h', '-?', '/h', '/?']
// The global options of `aspire --help` that take a value. The value comes before the subcommand.
const globalOptionsWithValue = new Set(['-l', '--log-level'])

// The words that run the command after them: shell keywords and wrapper programs. Each wrapper names its options that
// take a value, and the count of operands before the command, such as the duration of timeout.
const wrapper = (optionsWithValue = [], operands = 0) => ({ optionsWithValue: new Set(optionsWithValue), operands })
const wrappers = new Map([
  ...['!', '{', 'then', 'do', 'else', 'if', 'elif', 'while', 'until', 'nohup', 'builtin', 'unbuffer'].map((name) => [name, wrapper()]),
  ['command', wrapper()],
  ['exec', wrapper(['-a'])],
  ['time', wrapper(['-f', '-o'])],
  ['env', wrapper(['-u', '-C', '-S', '-P', '--unset', '--chdir', '--split-string'])],
  ['sudo', wrapper(['-u', '-g', '-C', '-D', '-p', '-r', '-t', '-T', '-U', '--user', '--group', '--chdir', '--prompt'])],
  ['doas', wrapper(['-u', '-C'])],
  ['nice', wrapper(['-n', '--adjustment'])],
  ['ionice', wrapper(['-c', '-n', '-p'])],
  ['stdbuf', wrapper(['-i', '-o', '-e'])],
  ['caffeinate', wrapper(['-t', '-w'])],
  ['watch', wrapper(['-n', '--interval'])],
  ['timeout', wrapper(['-s', '-k', '--signal', '--kill-after'], 1)],
  ['gtimeout', wrapper(['-s', '-k', '--signal', '--kill-after'], 1)],
  ['xargs', wrapper(['-a', '-d', '-E', '-I', '-J', '-L', '-n', '-P', '-R', '-s'])],
])

const programName = (word) => word?.split('/').at(-1)

// The words of a segment from its command on, after the variable assignments and the wrappers. A quoted word keeps its
// spaces and loses its quotes.
function commandWords(segment) {
  const words = [...segment.matchAll(/(?:"[^"]*"|\S)+/g)].map(([word]) => word.replaceAll('"', ''))
  let i = 0
  while (i < words.length) {
    if (/^\w+=/.test(words[i])) {
      i++
      continue
    }
    const runner = wrappers.get(programName(words[i]))
    if (!runner) break
    i++
    while (words[i]?.startsWith('-') && words[i] !== '--') i += runner.optionsWithValue.has(words[i]) ? 2 : 1
    if (words[i] === '--') i++
    i += runner.operands
  }
  return words.slice(i)
}

// The arguments of an Aspire CLI call, up to a `--` that starts the arguments of the AppHost.
function aspireArguments(words) {
  const name = programName(words[0])
  let rest
  if (name === 'dotnet' && words[1] === 'aspire') rest = words.slice(2)
  else if (name === 'dotnet' && words[1] === 'tool' && words[2] === 'run' && words[3] === 'aspire') rest = words.slice(4)
  else if (name === 'aspire') rest = words.slice(1)
  else return undefined
  return rest.includes('--') ? rest.slice(0, rest.indexOf('--')) : rest
}

function subcommandOf(args) {
  for (let i = 0; i < args.length; i++) {
    if (globalOptionsWithValue.has(args[i])) i++
    else if (!args[i].startsWith('-')) return args[i]
  }
}

function hasFlag(args, flag) {
  return args.some((arg) => arg === flag || arg.startsWith(`${flag}=`))
}

// `--isolated`, `--isolated true`, and `--isolated=true` turn it on. `--isolated false` and `--isolated=false` do not.
function isIsolated(args) {
  const i = args.findLastIndex((arg) => /^--isolated([=:]|$)/.test(arg))
  if (i < 0) return false
  const value = args[i].slice('--isolated='.length) || (/^(true|false)$/i.test(args[i + 1]) ? args[i + 1] : 'true')
  return value.toLowerCase() !== 'false'
}

// The directory that `cd <dir>` or `pushd <dir>` moves to. `cd -` and a directory with a variable keep the current one.
function changedDirectory(words, cwd) {
  if (words[0] !== 'cd' && words[0] !== 'pushd') return cwd
  const target = words.slice(1).find((word) => word === '-' || !word.startsWith('-'))
  if (target === '-') return cwd
  if (target === undefined || target === '~') return homedir()
  if (target.startsWith('~/')) return resolve(homedir(), target.slice(2))
  if (target.includes('$')) return cwd
  return resolve(cwd, target)
}

// The folder of the --apphost path, or the nearest folder above it that exists, so that the worktree check reads the
// checkout of the AppHost and not only the current directory. With no --apphost, the current directory.
function appHostDirectory(args, cwd) {
  const at = args.findIndex((arg) => arg === '--apphost' || arg.startsWith('--apphost='))
  if (at < 0) return cwd
  const value = args[at].includes('=') ? args[at].slice('--apphost='.length) : args[at + 1]
  if (!value || value.includes('$')) return cwd
  let directory = resolve(cwd, value)
  while (!existsSync(directory) || !statSync(directory).isDirectory()) {
    if (dirname(directory) === directory) return cwd
    directory = dirname(directory)
  }
  return directory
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

function refusal(command, startDirectory) {
  let cwd = startDirectory
  for (const segment of commandSegments(command, { keepQuotedText: true })) {
    const words = commandWords(segment)
    cwd = changedDirectory(words, cwd)
    const args = aspireArguments(words)
    if (!args || helpFlags.some((flag) => args.includes(flag))) continue
    const subcommand = subcommandOf(args)
    if (!selectsAppHost.has(subcommand)) continue
    // The Aspire CLI refuses --apphost with --dashboard-url, which reads a dashboard and no AppHost.
    if (!hasFlag(args, '--apphost') && !hasFlag(args, '--dashboard-url'))
      return `Add --apphost FullstackTemplate.AppHost and run the command from the root of your checkout.
Without it, the Aspire CLI picks an AppHost under the current directory, and the worktrees under .claude/worktrees/ hold more than one.`
    if ((subcommand === 'start' || subcommand === 'run') && !isIsolated(args) && inWorktree(appHostDirectory(args, cwd)))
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
