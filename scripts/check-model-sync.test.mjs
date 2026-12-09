// Runs check-model-sync.mjs in small git repos that hold the three model skills and the code that they cover.
// node --test scripts/check-model-sync.test.mjs
import { execFileSync, spawnSync } from 'node:child_process'
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { dirname, join, resolve } from 'node:path'
import { after, describe, it } from 'node:test'
import assert from 'node:assert/strict'

const script = resolve(import.meta.dirname, 'check-model-sync.mjs')
const scratch = mkdtempSync(join(tmpdir(), 'check-model-sync-'))
after(() => rmSync(scratch, { recursive: true, force: true }))

const appDbContext = `namespace FullstackTemplate.Server.Databases;

public class AppDbContext(DbContextOptions options) : DbContext(options)
{
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<User> Users => Set<User>();

    public override int SaveChanges()
    {
        var entries = PrepareWrite();
        return base.SaveChanges();
    }

    private IReadOnlyList<Entry> PrepareWrite()
    {
        var deleted = ChangeTracker.Entries().Where(e => e.State == EntityState.Deleted).ToList();
        return deleted;
    }

    private void StampEntities()
    {
        foreach (var entry in ChangeTracker.Entries())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.Stamp();
                    break;
            }
        }
    }
}
`

const store = `namespace FullstackTemplate.Bff.Sessions;

public class Store
{
    public Task CreateAsync() => Task.CompletedTask;

    public Task ReadAsync() => Task.CompletedTask;
}

public class SessionCleaner
{
    public Task RunAsync()
    {
        return Task.CompletedTask;
    }
}
`

const packages = `<Project>
  <ItemGroup>
    <PackageVersion Include="BackWave" Version="1.9.0" />
    <PackageVersion Include="BackWave.Postgres" Version="1.9.0" />
    <PackageVersion Include="Shouldly" Version="4.3.0" />
  </ItemGroup>
</Project>
`

const skills = {
  'object-storage-lifecycle': (sync) => `# Object storage

## Does your change touch the verified code

The sync commit is \`${sync}\`.

| Model | Code |
|---|---|
| \`NewRequest\` | \`Databases/AppDbContext.cs\`: \`PrepareWrite\` |
| \`Claim\` | \`Directory.Packages.props\`: \`BackWave\` |
`,
  'membership-lifecycle': (sync) => `# Membership

## What the model treats as one step

Each action names its code.

## Coverage record

Sync commit: \`${sync}\`. The model describes these files at this commit.

- \`FullstackTemplate.Server/Databases/AppDbContext.cs\` - the soft delete of an \`EntityState.Deleted\` entry
`,
  'bff-session-lifecycle': (sync) => `# BFF session

## Coverage

Sync commit: \`${sync}\`. The model describes these files at this commit:

- \`FullstackTemplate.Bff/Sessions/Store.cs\`: \`CreateAsync\`, \`SessionCleaner\`
`,
}

let repos = 0

// A repo whose main branch has the covered code in one commit and the model skills, synced to that commit, in the next.
function makeRepo() {
  const dir = join(scratch, `repo-${repos++}`)
  mkdirSync(dir)
  const git = (...args) => execFileSync('git', args, { cwd: dir, encoding: 'utf8' }).trim()
  const write = (path, text) => {
    mkdirSync(dirname(join(dir, path)), { recursive: true })
    writeFileSync(join(dir, path), text)
  }
  const read = (path) => readFileSync(join(dir, path), 'utf8')
  const edit = (path, from, to) => {
    const text = read(path)
    assert.ok(text.includes(from), `${path} has no "${from}"`)
    write(path, text.replace(from, to))
  }
  const commit = (message) => {
    git('add', '-A')
    git('-c', 'user.name=test', '-c', 'user.email=test@example.com', 'commit', '--quiet', '-m', message)
    return git('rev-parse', 'HEAD')
  }
  const setSync = (model, sha) => {
    const path = `.agents/skills/${model}/SKILL.md`
    write(path, read(path).replace(/`[0-9a-f]{7,40}`/, `\`${sha}\``))
  }
  const run = (...args) => {
    const result = spawnSync(process.execPath, [script, ...args], { cwd: dir, encoding: 'utf8' })
    return { status: result.status, stdout: result.stdout, stderr: result.stderr }
  }

  git('init', '--quiet', '--initial-branch=main')
  write('.gitattributes', '*.cs diff=csharp\n')
  write('FullstackTemplate.Server/Databases/AppDbContext.cs', appDbContext)
  write('FullstackTemplate.Bff/Sessions/Store.cs', store)
  write('Directory.Packages.props', packages)
  const codeCommit = commit('feat: add the covered code')
  for (const [model, skill] of Object.entries(skills)) {
    write(`.agents/skills/${model}/SKILL.md`, skill(codeCommit.slice(0, 8)))
    write(`.agents/skills/${model}/model/Spec.tla`, '---- MODULE Spec ----\n====\n')
    write(`.agents/skills/${model}/check.sh`, '#!/bin/sh\n')
  }
  commit('docs: add the model skills')
  return { dir, git, write, read, edit, commit, setSync, run }
}

const insidePrepareWrite = ['.Where(e => e.State == EntityState.Deleted).ToList();', '.Where(e => e.State == EntityState.Deleted).ToArray();']
const appDbContextPath = 'FullstackTemplate.Server/Databases/AppDbContext.cs'

describe('check-model-sync', () => {
  it('passes when no covered code changed after the sync commit', () => {
    const repo = makeRepo()

    const result = repo.run('--base', 'HEAD')

    assert.equal(result.status, 0, result.stderr)
  })

  it('fails a branch that names one of its own commits as the sync commit, which a squash merge drops from main', () => {
    const repo = makeRepo()
    repo.git('switch', '--quiet', '-c', 'feature')
    repo.edit(appDbContextPath, ...insidePrepareWrite)
    const branchCommit = repo.commit('fix: change PrepareWrite')
    repo.setSync('object-storage-lifecycle', branchCommit.slice(0, 8))
    repo.commit('docs: move the sync commit')

    const result = repo.run('--base', 'main')

    assert.equal(result.status, 1)
    assert.match(result.stderr, /object-storage-lifecycle\/SKILL\.md: the sync commit [0-9a-f]+ is a commit of this branch/)
    assert.match(result.stderr, /name a commit of main/)
  })

  it('passes a branch that changes covered code and the model folder in the same change', () => {
    const repo = makeRepo()
    repo.git('switch', '--quiet', '-c', 'feature')
    repo.edit(appDbContextPath, ...insidePrepareWrite)
    repo.commit('fix: change PrepareWrite')
    repo.write('.agents/skills/object-storage-lifecycle/model/Spec.tla', '---- MODULE Spec ----\n\\* changed\n====\n')
    repo.write('.agents/skills/membership-lifecycle/model/Spec.tla', '---- MODULE Spec ----\n\\* changed\n====\n')
    repo.commit('docs: check the models against the change')

    const result = repo.run('--base', 'main')

    assert.equal(result.status, 0, result.stderr)
  })

  it('fails a branch that changes covered code and not the model', () => {
    const repo = makeRepo()
    repo.git('switch', '--quiet', '-c', 'feature')
    repo.edit(appDbContextPath, ...insidePrepareWrite)
    repo.commit('fix: change PrepareWrite')

    const result = repo.run('--base', 'main')

    assert.equal(result.status, 1)
    assert.match(result.stderr, /changes code that the object-storage-lifecycle model covers/)
  })

  describe('counts a change to a covered file only when it touches a member that the coverage record names', () => {
    const changes = {
      'a new DbSet in AppDbContext.cs': [appDbContextPath, 'Users => Set<User>();', 'Users => Set<User>();\n    public DbSet<Gizmo> Gizmos => Set<Gizmo>();'],
      'a change in another method of AppDbContext.cs': [appDbContextPath, 'entry.Entity.Stamp();', 'entry.Entity.Stamp(now);'],
      'a Shouldly bump': ['Directory.Packages.props', '"Shouldly" Version="4.3.0"', '"Shouldly" Version="4.4.0"'],
      'a change in a method that the record does not name': ['FullstackTemplate.Bff/Sessions/Store.cs', 'ReadAsync() => Task.CompletedTask', 'ReadAsync() => Task.Delay(1)'],
      'a change in PrepareWrite': [appDbContextPath, 'return deleted;', 'return deleted.AsReadOnly();'],
      'a BackWave bump': ['Directory.Packages.props', '"BackWave" Version="1.9.0"', '"BackWave" Version="1.10.0"'],
      'a change in a method of a class that the record names': ['FullstackTemplate.Bff/Sessions/Store.cs', 'return Task.CompletedTask;', 'return Task.Delay(1);'],
      'a change in a named method': ['FullstackTemplate.Bff/Sessions/Store.cs', 'CreateAsync() => Task.CompletedTask', 'CreateAsync() => Task.Delay(1)'],
    }
    const counted = {
      'a new DbSet in AppDbContext.cs': [],
      'a change in another method of AppDbContext.cs': [],
      'a Shouldly bump': [],
      'a change in a method that the record does not name': [],
      // PrepareWrite holds the EntityState.Deleted that the membership record names.
      'a change in PrepareWrite': ['object-storage-lifecycle', 'membership-lifecycle'],
      'a BackWave bump': ['object-storage-lifecycle'],
      'a change in a method of a class that the record names': ['bff-session-lifecycle'],
      'a change in a named method': ['bff-session-lifecycle'],
    }

    for (const [name, [path, from, to]] of Object.entries(changes)) {
      const models = counted[name]

      it(`${models.length === 0 ? 'ignores' : 'counts'} ${name}`, () => {
        const repo = makeRepo()
        const start = repo.git('rev-parse', 'HEAD')
        repo.edit(path, from, to)
        repo.commit(`chore: ${name}`)

        const result = repo.run('--base', 'HEAD')
        const changed = repo.run('--changed', start)

        assert.equal(result.status, models.length === 0 ? 0 : 1, result.stderr)
        for (const model of Object.keys(skills)) {
          assert.equal(result.stderr.includes(`the ${model} model covers`), models.includes(model), `${model}: ${result.stderr}`)
          assert.equal(changed.stdout.includes(`/${model}/check.sh`), models.includes(model), `${model}: ${changed.stdout}`)
        }
      })
    }
  })

  it('picks the check of a model whose folder changed', () => {
    const repo = makeRepo()
    const start = repo.git('rev-parse', 'HEAD')
    repo.write('.agents/skills/membership-lifecycle/model/Spec.tla', '---- MODULE Spec ----\n\\* changed\n====\n')
    repo.commit('docs: change the membership model')

    const changed = repo.run('--changed', start)

    assert.equal(changed.stdout.trim(), '.agents/skills/membership-lifecycle/check.sh')
  })

  it('warns and skips a model whose sync commit is not in the repo, as in an app that init.cs made', () => {
    const repo = makeRepo()
    repo.setSync('membership-lifecycle', 'deadbeef')
    repo.commit('docs: name a template commit')

    const result = repo.run('--base', 'HEAD')

    assert.equal(result.status, 0, result.stderr)
    assert.match(result.stdout, /^::warning::.*membership-lifecycle.*deadbeef.*set its sync commit to a commit of this repo/m)
  })

  it('fails a sync commit that is in the repo and not in the history of HEAD', () => {
    const repo = makeRepo()
    repo.git('switch', '--quiet', '-c', 'other')
    repo.write('notes.txt', 'a change off main\n')
    const otherCommit = repo.commit('docs: a commit off main')
    repo.git('switch', '--quiet', 'main')
    repo.setSync('membership-lifecycle', otherCommit.slice(0, 8))
    repo.commit('docs: name a commit of another branch')

    const result = repo.run('--base', 'HEAD')

    assert.equal(result.status, 1)
    assert.match(result.stderr, /membership-lifecycle\/SKILL\.md: the sync commit [0-9a-f]+ is not in the history of HEAD/)
  })

  it('fails in a shallow clone, where a sync commit can be missing for another reason', () => {
    const repo = makeRepo()
    repo.edit(appDbContextPath, 'Users => Set<User>();', 'Users => Set<User>();\n    public DbSet<Gizmo> Gizmos => Set<Gizmo>();')
    repo.commit('feat: add an entity')
    const clone = join(scratch, `clone-${repos++}`)
    execFileSync('git', ['clone', '--quiet', '--depth', '1', `file://${repo.dir}`, clone])

    const result = spawnSync(process.execPath, [script, '--base', 'HEAD'], { cwd: clone, encoding: 'utf8' })

    assert.equal(result.status, 1)
    assert.match(result.stderr, /fetch-depth: 0/)
  })
})
