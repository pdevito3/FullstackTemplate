// Fails when the code that a formal model covers changed and the model did not change with it.
// Each model skill names its sync commit and the code it covers in its SKILL.md. This script reads them from there.
//
// node scripts/check-model-sync.mjs [--base <ref>]
//   Fails when a change after the sync commit touches covered code and not the skill folder of the model, or when the
//   coverage record names a path or a member that is not in the code. Each commit of main is one change. The commits
//   after the merge base with --base are one change, so a branch can change the code and the model in two commits.
//   The sync commit must be a commit of the base. The repo merges a branch as one squash commit, so a commit of the
//   branch is not in main after the merge. A branch that changes covered code changes the model folder, and keeps the
//   sync commit on the base or moves it to the merge commit after the merge.
//   When the repo has no sync commit, as in an app that scripts/init.cs made, the script warns and skips the model.
// node scripts/check-model-sync.mjs --changed <ref>
//   Prints the check.sh of each model whose covered code or skill folder changed between <ref> and HEAD.
import { execFileSync } from 'node:child_process'
import { existsSync, readFileSync } from 'node:fs'
import { dirname, join } from 'node:path'

const root = git('rev-parse', '--show-toplevel').trim()
process.chdir(root)

// `sections` are the headings of SKILL.md that hold the coverage record. `base` is the folder of a short path.
const models = [
  { name: 'object-storage-lifecycle', sections: ['Does your change touch the verified code'], base: 'FullstackTemplate.Server/' },
  { name: 'membership-lifecycle', sections: ['What the model treats as one step', 'Coverage record'] },
  { name: 'bff-session-lifecycle', sections: ['Coverage'] },
]

// Commits that changed covered code after the sync commit, and that no one has checked against the model yet.
// Remove an entry when you check the model. Do not add an entry to make CI pass: check the model.
const notYetChecked = {}

const codeRoots = ['FullstackTemplate.Server', 'FullstackTemplate.Bff']
const sha = /^[0-9a-f]{7,40}$/
// A token that ends with / names the base folder of the short paths, not covered code.
const pathToken = /^[\w.-]+(\/[\w.-]+)*$/
const fileName = /\.(cs|csproj|props|json)$/
const member = /^[A-Za-z_]\w*(\.[A-Za-z_]\w*)*$/

function git(...args) {
  return execFileSync('git', args, { encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 })
}

function gitOk(...args) {
  try {
    execFileSync('git', args, { stdio: 'ignore' })
    return true
  } catch {
    return false
  }
}

function sectionText(skill, model) {
  const lines = readFileSync(skill, 'utf8').split('\n')
  const parts = model.sections.map((heading) => {
    const start = lines.findIndex((line) => line === `## ${heading}`)
    if (start < 0) throw new Error(`${skill} has no "## ${heading}" section. Restore the coverage record of the model.`)
    const end = lines.findIndex((line, i) => i > start && line.startsWith('## '))
    return lines.slice(start + 1, end < 0 ? undefined : end)
  })
  return parts.flat()
}

// The parts of a line that name code: the Code cell of a table row, a list item, or a line of prose.
function codeText(line) {
  if (!line.startsWith('|')) return line
  const cells = line.split('|').slice(1, -1)
  return cells.length > 1 ? cells[1] : ''
}

// Splits text into sentences of backtick tokens. A sentence that says "before `<sha>`" names past code, so it is dropped.
function sentences(text) {
  const result = []
  let current = []
  let pastCode = false
  for (const [, token, prose] of text.matchAll(/`([^`]+)`|([^`]+)/g)) {
    if (token !== undefined) {
      if (sha.test(token) && /\bbefore\s*$/.test(current.at(-1)?.prose ?? '')) pastCode = true
      current.push({ token })
    } else {
      current.push({ prose })
      if (/\.(\s|$)/.test(prose)) {
        if (!pastCode) result.push(current)
        current = []
        pastCode = false
      }
    }
  }
  if (!pastCode) result.push(current)
  return result.map((parts) => parts.filter((part) => part.token !== undefined).map((part) => part.token))
}

function resolvePath(token, model, previous) {
  const candidates = [token, model.base && model.base + token, previous && join(dirname(previous), token)]
  return candidates.find((candidate) => candidate && existsSync(candidate))
}

function memberExists(name, scope) {
  // A query or index name such as invites.claim.find_tenant is one string. A C# member is a chain of words.
  const words = /^[a-z_.]+$/.test(name) && name.includes('.') ? [name] : name.split('.')
  return words.every((word) => gitOk('grep', '-q', '-w', '-F', word, '--', ...scope))
}

// The names that the .tla files of the model define. A coverage record names them next to the code, and they are not code.
function modelActions(model) {
  const folder = `.agents/skills/${model.name}/model`
  const tla = git('ls-files', '--', `${folder}/*.tla`).split('\n').filter(Boolean)
  const defined = tla.flatMap((file) => [...readFileSync(file, 'utf8').matchAll(/^(\w+)(?:\([^)]*\))?\s*==/gm)].map((m) => m[1]))
  return new Set(defined)
}

function readCoverage(model, problems) {
  const skill = `.agents/skills/${model.name}/SKILL.md`
  const lines = sectionText(skill, model)
  const text = lines.join('\n')
  const syncCommit = text.match(syncPattern)?.[1]
  if (!syncCommit) throw new Error(`${skill} names no sync commit. Write "Sync commit: \`<sha>\`" in its coverage record.`)

  const paths = new Set()
  const actions = modelActions(model)
  let inCode = false
  for (const line of lines) {
    if (line.startsWith('```')) {
      inCode = !inCode
      continue
    }
    if (inCode) {
      // The command that lists the commits since the sync commit names the covered paths after --.
      const listed = line.match(/^git log .* -- (.*)$/)?.[1]
      for (const path of listed?.split(/\s+/) ?? []) {
        if (path.includes('<')) continue
        if (existsSync(path)) paths.add(path)
        else problems.push(`${skill} lists \`${path}\` in its git log command, and that path does not exist. Update the coverage record and the model to the code as it is now.`)
      }
      continue
    }
    if (/^\|\s*-+/.test(line)) continue
    let lastFile
    for (const sentence of sentences(codeText(line))) {
      let file
      for (const token of sentence) {
        if (token.startsWith('model/') || sha.test(token) || actions.has(token)) continue
        if (pathToken.test(token) && (token.includes('/') || fileName.test(token))) {
          file = resolvePath(token, model, lastFile)
          lastFile = file ?? lastFile
          if (file) paths.add(file)
          else problems.push(`${skill} names \`${token}\`, and that path does not exist. Update the coverage record and the model to the code as it is now.`)
          continue
        }
        if (!line.startsWith('|') && !line.startsWith('- ')) continue
        if (!member.test(token)) continue
        if (!memberExists(token, file ? [file] : codeRoots)) {
          const where = file ? `\`${file}\`` : codeRoots.join(' or ')
          problems.push(`${skill} names \`${token}\`, and ${where} has no such member. Update the coverage record and the model to the code as it is now.`)
        }
      }
    }
  }
  if (paths.size === 0) throw new Error(`${skill} names no covered path. Restore the coverage record of the model.`)
  return { skill, syncCommit, paths: [...paths], folder: `.agents/skills/${model.name}` }
}

function touches(from, to, paths) {
  return git('diff', '--name-only', from, to, '--', ...paths).trim() !== ''
}

const syncPattern = /[Ss]ync commit(?: is|:) `([0-9a-f]{7,40})`/

function syncCommitAt(ref, skill) {
  if (!gitOk('cat-file', '-e', `${ref}:${skill}`)) return undefined
  return git('show', `${ref}:${skill}`).match(syncPattern)?.[1]
}

// A change syncs the model when it changes the model or moves the sync commit. A change to the prose of the skill does not.
function syncs(from, to, folder, skill) {
  return touches(from, to, [`${folder}/model`]) || syncCommitAt(from, skill) !== syncCommitAt(to, skill)
}

function checkSync(model, coverage, base, problems) {
  const { skill, syncCommit, paths, folder } = coverage
  if (!gitOk('cat-file', '-e', `${syncCommit}^{commit}`)) {
    console.log(
      `::warning::The ${model.name} model is not checked: its sync commit ${syncCommit} is not in this repo. ` +
        `Check the model against the code, then set its sync commit to a commit of this repo in ${skill}.`,
    )
    return false
  }
  if (!gitOk('merge-base', '--is-ancestor', syncCommit, 'HEAD')) {
    problems.push(`${skill}: the sync commit ${syncCommit} is not in the history of HEAD. Fetch the full history (fetch-depth: 0), or name a commit of main as the sync commit.`)
    return
  }
  const mergeBase = git('merge-base', base, 'HEAD').trim()
  if (!gitOk('merge-base', '--is-ancestor', syncCommit, mergeBase)) {
    problems.push(
      `${skill}: the sync commit ${syncCommit} is a commit of this branch, and a squash merge drops it from main. ` +
        `Change ${folder}/model in this branch, and name a commit of main as the sync commit, such as the merge base ` +
        `${mergeBase.slice(0, 8)}. After the merge, move the sync commit to the merge commit.`,
    )
    return
  }
  const changes = git('rev-list', '--first-parent', `${syncCommit}..${mergeBase}`).split('\n').filter(Boolean).map((c) => [`${c}^1`, c])
  if (git('rev-parse', 'HEAD').trim() !== mergeBase) changes.push([mergeBase, 'HEAD'])

  const allowed = Object.entries(notYetChecked[model.name] ?? {})
  for (const [from, to] of changes) {
    if (!touches(from, to, paths) || syncs(from, to, folder, skill)) continue
    const commit = git('rev-parse', to).trim()
    if (allowed.some(([prefix]) => commit.startsWith(prefix))) continue
    const what = to === 'HEAD' ? `This branch (${from.slice(0, 8)}..HEAD)` : `${git('log', '-1', '--format=%h %s', to).trim()}`
    problems.push(
      `${what} changes code that the ${model.name} model covers, and does not change ${folder}/model or move its sync commit. ` +
        `Check the model against the new code: update the action and the coverage record that name the changed code, ` +
        `run its check.sh, and move the sync commit in ${skill}. Changed covered files: ` +
        git('diff', '--name-only', from, to, '--', ...paths).trim().split('\n').join(', '),
    )
  }
  return true
}

const args = process.argv.slice(2)
const option = (name) => (args.includes(name) ? args[args.indexOf(name) + 1] : undefined)
const problems = []
const coverages = models.map((model) => readCoverage(model, problems))

if (option('--changed')) {
  const from = git('merge-base', option('--changed'), 'HEAD').trim()
  for (const coverage of coverages) {
    if (!touches(from, 'HEAD', [...coverage.paths, coverage.folder])) continue
    console.log([`${coverage.folder}/check.sh`, `${coverage.folder}/model/check.sh`].find((path) => existsSync(path)))
  }
} else {
  // A shallow clone can lack a sync commit that the repo has, so the warning for a missing sync commit would hide a fault.
  if (git('rev-parse', '--is-shallow-repository').trim() === 'true') {
    console.error('error: This clone is shallow, so it can lack the sync commits. Fetch the full history (fetch-depth: 0).')
    process.exit(1)
  }
  const base = option('--base') ?? 'HEAD'
  const checked = models.filter((model, i) => checkSync(model, coverages[i], base, problems))
  for (const problem of problems) console.error(`error: ${problem}`)
  if (problems.length > 0) process.exit(1)
  console.log(`${checked.length} of the ${models.length} formal models are in sync with the code they cover.`)
}
