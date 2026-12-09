// Runs check-model-sync.mjs in small git repos that hold the three model skills and the code that they cover.
// node --test scripts/check-model-sync.test.mjs
import { execFileSync, spawnSync } from 'node:child_process'
import { copyFileSync, mkdirSync, mkdtempSync, readFileSync, renameSync, rmSync, writeFileSync } from 'node:fs'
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
    public Task CreateAsync() => Run(async () =>
        {
            await Task.Yield();
        },
        () => Task.FromResult(true));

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

const attachmentStorage = `namespace FullstackTemplate.Server.Domain.Attachments;

public class AttachmentStorage
{
    public Task AddAsync() => Task.CompletedTask;

    public string PresignGet() => "get";
}
`

const fileType = `namespace FullstackTemplate.Server.Domain.Attachments;

public enum FileType { Pdf }
`

const migrationHostedService = `namespace FullstackTemplate.Server.Databases;

public sealed class MigrationHostedService
{
    public Task StartAsync() => Task.CompletedTask;
}
`

const user = `namespace FullstackTemplate.Server.Domain.Users;

public class User
{
    public static User Create(string name)
    {
        var user = new User
        {
            Name = name,
        };
        user._roles.Add(RoleAssignment.Create(user, Role.Of(name)));
        user.ComputePermissions();
        return user;
    }

    public void Rename(string name)
    {
        Name = name;
        ComputePermissions();
    }

    private void ComputePermissions()
    {
        _permissions.Clear();
    }

    public static void Listen(Events events)
    {
        events.OnRoleChange = change =>
        {
            change.Apply();
        };
        events.OnRename = rename =>
        {
            rename.Apply();
        };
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
| \`StartAdd\` | \`Domain/Attachments/AttachmentStorage.cs\`: \`AddAsync\` |

The handlers are in \`FullstackTemplate.Server/Domain/Attachments\`.

\`\`\`sh
git log --oneline ${sync}..HEAD -- FullstackTemplate.Server/Domain/Attachments FullstackTemplate.Server/Databases/AppDbContext.cs FullstackTemplate.Server/Databases/MigrationHostedService.cs
\`\`\`
`,
  'membership-lifecycle': (sync) => `# Membership

## What the model treats as one step

Each action names its code.

## Coverage record

Sync commit: \`${sync}\`. The model describes these files at this commit.

- \`FullstackTemplate.Server/Databases/AppDbContext.cs\` - the soft delete of an \`EntityState.Deleted\` entry
- \`FullstackTemplate.Server/Domain/Users/User.cs\` - the role of a new user (\`Role\`, \`RoleAssignment\`), \`ComputePermissions\`, \`OnRoleChange\`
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
  write('FullstackTemplate.Server/Domain/Attachments/AttachmentStorage.cs', attachmentStorage)
  write('FullstackTemplate.Server/Domain/Attachments/FileType.cs', fileType)
  write('FullstackTemplate.Server/Databases/MigrationHostedService.cs', migrationHostedService)
  write('FullstackTemplate.Server/Domain/Users/User.cs', user)
  const codeCommit = commit('feat: add the covered code')
  for (const [model, skill] of Object.entries(skills)) {
    write(`.agents/skills/${model}/SKILL.md`, skill(codeCommit.slice(0, 8)))
    write(`.agents/skills/${model}/model/Spec.tla`, '---- MODULE Spec ----\n====\n')
    write(`.agents/skills/${model}/check.sh`, '#!/bin/sh\n')
  }
  commit('docs: add the model skills')
  return { dir, git, write, read, edit, commit, setSync, run }
}

// The record that scripts/init.cs writes when it renames the template to Acme.Shop.
const initRename = {
  pattern: 'Projects\\.FullstackTemplate_|(?<!pdevito3/)FullstackTemplate|(?<!pdevito3/)fullstacktemplate|fullstack-template|Fullstack Template',
  names: {
    'Projects.FullstackTemplate_': 'Projects.Acme_Shop_',
    FullstackTemplate: 'Acme.Shop',
    fullstacktemplate: 'acme.shop',
    'fullstack-template': 'acme-shop',
    'Fullstack Template': 'Acme Shop',
  },
}

// Does what scripts/init.cs does to a clone of the template, with this script in it, then makes the change of `alsoDo`,
// and commits the result. Returns a function that runs the renamed copy of the script, as the app runs it.
function makeApp(repo, alsoDo = () => {}) {
  mkdirSync(join(repo.dir, 'scripts'), { recursive: true })
  copyFileSync(script, join(repo.dir, 'scripts/check-model-sync.mjs'))
  repo.commit('chore: add the model sync script')
  const rename = (text) => text.replace(new RegExp(initRename.pattern, 'g'), (match) => initRename.names[match])
  for (const file of repo.git('ls-files').split('\n')) {
    repo.write(file, rename(repo.read(file)))
    if (rename(file) !== file) {
      mkdirSync(dirname(join(repo.dir, rename(file))), { recursive: true })
      renameSync(join(repo.dir, file), join(repo.dir, rename(file)))
    }
  }
  repo.write('scripts/init-rename.json', `${JSON.stringify(initRename, null, 2)}\n`)
  alsoDo()
  repo.commit('chore: make Acme.Shop')
  return (...args) => {
    const result = spawnSync(process.execPath, ['scripts/check-model-sync.mjs', ...args], { cwd: repo.dir, encoding: 'utf8' })
    return { status: result.status, stdout: result.stdout, stderr: result.stderr }
  }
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
      'a change in a named method': ['FullstackTemplate.Bff/Sessions/Store.cs', 'await Task.Yield();', 'await Task.Delay(1);'],
      'a change after a lambda in a named expression-bodied method': ['FullstackTemplate.Bff/Sessions/Store.cs', 'Task.FromResult(true)', 'Task.FromResult(false)'],
      'a change to a file that only a named folder holds': ['FullstackTemplate.Server/Domain/Attachments/FileType.cs', '{ Pdf }', '{ Pdf, Png }'],
      'a change in a method that the record does not name, in a named folder': ['FullstackTemplate.Server/Domain/Attachments/AttachmentStorage.cs', '=> "get"', '=> "url"'],
      'a new property in the initializer of a method that holds a named member': ['FullstackTemplate.Server/Domain/Users/User.cs', 'Name = name,', 'Name = name,\n            Nickname = name,'],
      'a change in a method that calls a named member': ['FullstackTemplate.Server/Domain/Users/User.cs', 'Name = name;', 'Name = name.Trim();'],
      'a change in a lambda that the record does not name': ['FullstackTemplate.Server/Domain/Users/User.cs', 'rename.Apply();', 'rename.Apply(true);'],
      'a change to a line that names a covered member': ['FullstackTemplate.Server/Domain/Users/User.cs', 'Role.Of(name)', 'Role.Of(name.Trim())'],
      'a change in a lambda that the record names': ['FullstackTemplate.Server/Domain/Users/User.cs', 'change.Apply();', 'change.Apply(true);'],
      'a change in a named method in a named folder': ['FullstackTemplate.Server/Domain/Attachments/AttachmentStorage.cs', 'AddAsync() => Task.CompletedTask', 'AddAsync() => Task.Delay(1)'],
      'a change to a file that the git log command lists and the table does not name': ['FullstackTemplate.Server/Databases/MigrationHostedService.cs', 'Task.CompletedTask', 'Task.Delay(1)'],
    }
    const counted = {
      'a new DbSet in AppDbContext.cs': [],
      'a change in another method of AppDbContext.cs': [],
      'a Shouldly bump': [],
      'a change in a method that the record does not name': [],
      'a change in PrepareWrite': ['object-storage-lifecycle'],
      'a BackWave bump': ['object-storage-lifecycle'],
      'a change in a method of a class that the record names': ['bff-session-lifecycle'],
      'a change in a named method': ['bff-session-lifecycle'],
      'a change after a lambda in a named expression-bodied method': ['bff-session-lifecycle'],
      'a change to a file that only a named folder holds': [],
      'a change in a method that the record does not name, in a named folder': [],
      'a change in a named method in a named folder': ['object-storage-lifecycle'],
      'a change to a file that the git log command lists and the table does not name': ['object-storage-lifecycle'],
      'a new property in the initializer of a method that holds a named member': [],
      'a change in a method that calls a named member': [],
      'a change in a lambda that the record does not name': [],
      'a change to a line that names a covered member': ['membership-lifecycle'],
      'a change in a lambda that the record names': ['membership-lifecycle'],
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

  it('fails a sync commit that is not in the repo, such as a typo or a commit that a squash dropped', () => {
    const repo = makeRepo()
    repo.setSync('membership-lifecycle', 'deadbeef')
    repo.commit('docs: name a commit that is not in the repo')

    const result = repo.run('--base', 'HEAD')

    assert.equal(result.status, 1)
    assert.match(result.stderr, /membership-lifecycle\/SKILL\.md: the sync commit deadbeef is not a commit of this repo/)
  })

  it('warns and skips a model whose sync commit is not in the repo, in an app that init.cs made', () => {
    const repo = makeRepo()
    const runApp = makeApp(repo)
    repo.setSync('membership-lifecycle', 'deadbeef')
    repo.commit('docs: name a template commit')

    const result = runApp('--base', 'HEAD')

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

  it('passes the commit of init.cs, which only renames the covered code and the model folders', () => {
    const repo = makeRepo()
    const runApp = makeApp(repo)

    const result = runApp('--base', 'HEAD')
    const changed = runApp('--changed', 'HEAD^1')

    assert.ok(repo.read('Acme.Shop.Server/Databases/AppDbContext.cs').includes('namespace Acme.Shop.Server.Databases;'))
    assert.equal(result.status, 0, result.stderr)
    assert.match(result.stdout, /3 of the 3 formal models are in sync/)
    assert.equal(changed.stdout, '')
  })

  it('fails a change to covered code after the commit of init.cs', () => {
    const repo = makeRepo()
    const runApp = makeApp(repo)
    repo.edit('Acme.Shop.Server/Databases/AppDbContext.cs', ...insidePrepareWrite)
    repo.commit('fix: change PrepareWrite')

    const result = runApp('--base', 'HEAD')
    const changed = runApp('--changed', 'HEAD^1')

    assert.equal(result.status, 1)
    assert.match(result.stderr, /fix: change PrepareWrite changes code that the object-storage-lifecycle model covers/)
    assert.match(result.stderr, /Changed covered files: Acme\.Shop\.Server\/Databases\/AppDbContext\.cs/)
    assert.match(changed.stdout, /object-storage-lifecycle\/check\.sh/)
  })

  it('counts a commit of init.cs that also changes covered code', () => {
    const repo = makeRepo()
    const runApp = makeApp(repo, () => repo.edit('Acme.Shop.Server/Databases/AppDbContext.cs', ...insidePrepareWrite))

    const result = runApp('--base', 'HEAD')

    assert.equal(result.status, 1)
    assert.match(result.stderr, /chore: make Acme\.Shop changes code that the object-storage-lifecycle model covers/)
  })

  it('picks the check of each model on the first commit of a repo, which has no parent', () => {
    const dir = join(scratch, `first-${repos++}`)
    mkdirSync(dir)
    const repo = makeRepo()
    execFileSync('git', ['clone', '--quiet', repo.dir, dir])
    execFileSync('git', ['checkout', '--quiet', '--orphan', 'first'], { cwd: dir })
    execFileSync('git', ['-c', 'user.name=test', '-c', 'user.email=test@example.com', 'commit', '--quiet', '-m', 'first'], { cwd: dir })

    const changed = spawnSync(process.execPath, [script, '--changed', 'HEAD^1'], { cwd: dir, encoding: 'utf8' })

    assert.equal(changed.status, 0, changed.stderr)
    assert.equal(changed.stdout.trim().split('\n').length, 3, changed.stdout)
    assert.match(changed.stderr, /HEAD\^1 is not a commit/)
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
