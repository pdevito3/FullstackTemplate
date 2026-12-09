import { execFileSync, spawnSync } from 'node:child_process'
import { mkdtempSync, readFileSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join, resolve } from 'node:path'

import { afterAll, describe, expect, it } from 'vitest'
import * as z from 'zod'

const repoRoot = resolve(import.meta.dirname, '..')

const settingsSchema = z.object({
  hooks: z.object({ PreToolUse: z.array(z.object({ matcher: z.string(), hooks: z.array(z.object({ command: z.string() })) })) }),
})

// A main checkout and a worktree of it, so that the result does not depend on where the test runs.
const scratch = mkdtempSync(join(tmpdir(), 'aspire-stack-flags-'))
const mainCheckout = join(scratch, 'main')
const worktree = join(scratch, 'worktree')
const spacedWorktree = join(scratch, 'work tree')
const git = (...args: string[]) => execFileSync('git', args, { cwd: scratch, stdio: 'ignore' })

git('init', '--quiet', mainCheckout)

git('-C', mainCheckout, '-c', 'user.name=test', '-c', 'user.email=test@example.com', 'commit', '--quiet', '--allow-empty', '-m', 'start')

git('-C', mainCheckout, 'worktree', 'add', '--quiet', worktree)

git('-C', mainCheckout, 'worktree', 'add', '--quiet', '-b', 'spaced', spacedWorktree)

afterAll(() => rmSync(scratch, { recursive: true, force: true }))

function runHook(command: string, cwd: string) {
  const settings = settingsSchema.parse(JSON.parse(readFileSync(resolve(repoRoot, '.claude/settings.json'), 'utf8')))
  const hook = settings.hooks.PreToolUse.find((candidate) => candidate.matcher === 'Bash')?.hooks.find((candidate) => candidate.command.includes('aspire-stack-flags'))

  return spawnSync('sh', ['-c', hook?.command ?? 'exit 99'], {
    input: JSON.stringify({ tool_name: 'Bash', tool_input: { command }, cwd }),
    env: { ...process.env, CLAUDE_PROJECT_DIR: repoRoot },
    encoding: 'utf8',
  })
}

describe('the agent hook that keeps an Aspire command on its own stack', () => {
  it.each([
    'dotnet aspire describe',
    'dotnet aspire wait server --status healthy',
    'dotnet aspire otel logs server --severity Error',
    'dotnet aspire resource server restart',
    'dotnet aspire stop',
    'aspire logs server -n 100',
    'cd /repo && dotnet aspire start --isolated --non-interactive',
    'dotnet aspire run -- --apphost FullstackTemplate.AppHost',
    'time dotnet aspire describe --format Json | jq .',
    'dotnet tool run aspire describe',
    'timeout 600 dotnet aspire start --non-interactive',
    'timeout -s KILL 5m dotnet aspire wait server',
    'dotnet aspire --log-level Debug start --non-interactive',
    'dotnet aspire -l Debug describe',
    'sudo dotnet aspire describe',
    'sudo -u paul dotnet aspire describe',
    'time -p dotnet aspire describe',
    'nice -n 10 dotnet aspire describe',
    'env -u HOME ASPIRE_X=1 dotnet aspire describe',
    'nohup dotnet aspire logs server &',
    'echo server | xargs -I {} dotnet aspire logs {}',
  ])('refuses %s, which has no --apphost', (command) => {
    const result = runHook(command, mainCheckout)

    expect(result.status).toBe(2)
    expect(result.stderr).toContain('Add --apphost FullstackTemplate.AppHost')
  })

  it.each([
    'dotnet aspire start --non-interactive --apphost FullstackTemplate.AppHost',
    'dotnet aspire run --apphost FullstackTemplate.AppHost -- --isolated',
    'dotnet aspire start --apphost=FullstackTemplate.AppHost',
    'dotnet tool run aspire start --non-interactive --apphost FullstackTemplate.AppHost',
    'dotnet aspire start --isolated=false --apphost FullstackTemplate.AppHost',
    'dotnet aspire start --isolated false --apphost FullstackTemplate.AppHost',
    'timeout 600 dotnet aspire start --non-interactive --apphost FullstackTemplate.AppHost',
    'dotnet aspire start --dashboard-url http://localhost:18888',
  ])('refuses %s in a worktree, which has no --isolated', (command) => {
    const result = runHook(command, worktree)

    expect(result.status).toBe(2)
    expect(result.stderr).toContain('Add --isolated')
  })

  it.each([
    'dotnet aspire start --isolated --non-interactive --apphost FullstackTemplate.AppHost',
    'dotnet aspire describe --apphost FullstackTemplate.AppHost',
    'dotnet aspire start --isolated=true --apphost FullstackTemplate.AppHost',
    'timeout 600 dotnet aspire start --isolated --non-interactive --apphost FullstackTemplate.AppHost',
    'dotnet aspire --log-level Debug ps',
    'aspire /?',
    'dotnet aspire otel logs --dashboard-url http://localhost:18888',
    'dotnet aspire otel spans server --dashboard-url=http://localhost:18888',
    'dotnet aspire ps',
    'dotnet aspire doctor',
    'dotnet aspire --version',
    'dotnet aspire start --help',
    'dotnet aspire start -h',
    'aspire -?',
    'dotnet aspire start -?',
    'aspire update',
    'dotnet aspire update',
    'aspire update --self',
    'dotnet tool run aspire start --isolated --non-interactive --apphost FullstackTemplate.AppHost',
    'dotnet tool restore',
    'echo "dotnet aspire start"',
    'git commit -m "run dotnet aspire describe"',
    'grep -rn "aspire describe" docs',
  ])('allows %s in a worktree', (command) => {
    const result = runHook(command, worktree)

    expect(result.status).toBe(0)
    expect(result.stderr).toBe('')
  })

  it.each([
    `cd ${worktree} && dotnet aspire start --apphost FullstackTemplate.AppHost`,
    'cd ../worktree && dotnet aspire start --apphost FullstackTemplate.AppHost',
    `cd "${worktree}" && dotnet aspire start --apphost FullstackTemplate.AppHost`,
    `dotnet aspire start --non-interactive --apphost ${worktree}/FullstackTemplate.AppHost`,
    `cd "${spacedWorktree}" && dotnet aspire start --apphost FullstackTemplate.AppHost`,
    `cd '${spacedWorktree}' && dotnet aspire start --apphost FullstackTemplate.AppHost`,
    `dotnet aspire start --apphost "${spacedWorktree}/FullstackTemplate.AppHost"`,
  ])('refuses %s from the main checkout, because the cd or the AppHost path is in a worktree', (command) => {
    const result = runHook(command, mainCheckout)

    expect(result.status).toBe(2)
    expect(result.stderr).toContain('Add --isolated')
  })

  it('allows a start with no --isolated after a cd from a worktree into the main checkout', () => {
    const result = runHook(`cd ${mainCheckout} && dotnet aspire start --non-interactive --apphost FullstackTemplate.AppHost`, worktree)

    expect(result.status).toBe(0)
    expect(result.stderr).toBe('')
  })

  it('refuses a start with no --isolated after a cd - in a worktree, which stays in the worktree for the hook', () => {
    const result = runHook('cd - && dotnet aspire start --non-interactive --apphost FullstackTemplate.AppHost', worktree)

    expect(result.status).toBe(2)
    expect(result.stderr).toContain('Add --isolated')
  })

  it('allows a start with no --isolated in the main checkout', () => {
    const result = runHook('dotnet aspire start --non-interactive --apphost FullstackTemplate.AppHost', mainCheckout)

    expect(result.status).toBe(0)
    expect(result.stderr).toBe('')
  })
})
