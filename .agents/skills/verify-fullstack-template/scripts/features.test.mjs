import assert from 'node:assert/strict'
import { readdirSync, readFileSync } from 'node:fs'
import path from 'node:path'
import { test } from 'node:test'
import { fileURLToPath } from 'node:url'

const skillDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..')
const featuresDir = path.join(skillDir, 'features')
const recipesDir = path.join(skillDir, 'recipes')

const sections = ['Sub-features', 'How to get to it (user POV)', 'Driving it with browse.mjs', 'Gotchas']

function filesUnder(dir, extension) {
  return readdirSync(dir, { recursive: true })
    .filter((file) => file.endsWith(extension))
    .map((file) => file.split(path.sep).join('/'))
    .sort()
}

const featureFiles = filesUnder(featuresDir, '.md').filter((file) => file !== 'README.md')
const recipeFiles = filesUnder(recipesDir, '.mjs')

// The lines outside code fences, so that a `#` comment in a sample is not a heading.
function proseLines(text) {
  let inFence = false
  return text.split('\n').map((line) => {
    if (line.trimStart().startsWith('```')) {
      inFence = !inFence
      return ''
    }
    return inFence ? '' : line
  })
}

test('each feature file has an H1, a paragraph, and the four H2 sections in order', () => {
  for (const file of featureFiles) {
    const lines = proseLines(readFileSync(path.join(featuresDir, file), 'utf8'))
    const headings = lines.map((line, index) => ({ line, index })).filter(({ line }) => /^#{1,6} /.test(line))

    assert.match(
      lines[0],
      /^# \S/,
      `features/${file}: the first line must be the H1 title. Start the file with "# <feature name>", as the feature entry contract of features/README.md says.`,
    )

    const firstText = lines.slice(1).find((line) => line.trim() !== '' && !line.startsWith('<!--'))
    assert.ok(
      firstText !== undefined && !firstText.startsWith('#'),
      `features/${file}: put one paragraph about the user-visible behavior between the H1 and "## ${sections[0]}".`,
    )

    const h1s = headings.filter(({ line }) => line.startsWith('# '))
    assert.equal(h1s.length, 1, `features/${file}: has ${h1s.length} H1 headings. Keep only the H1 title on the first line.`)

    const h2s = headings.filter(({ line }) => line.startsWith('## ')).map(({ line }) => line.slice(3).trim())
    assert.deepEqual(
      h2s,
      sections,
      `features/${file}: the H2 sections are ${JSON.stringify(h2s)}. Use exactly ${sections.map((s) => `"## ${s}"`).join(', ')} in this order. Put other content under H3 in one of them.`,
    )

    const drivingIndex = headings.find(({ line }) => line === `## ${sections[2]}`).index
    const drivingFirst = lines.slice(drivingIndex + 1).find((line) => line.trim() !== '')
    assert.ok(
      drivingFirst?.startsWith('Preconditions:'),
      `features/${file}: the first line under "## ${sections[2]}" is ${JSON.stringify(drivingFirst)}. Start the section with "Preconditions:" and the state that the recipe needs.`,
    )
  }
})

test('features/README.md links each feature file, and each link names a feature file', () => {
  const readme = readFileSync(path.join(featuresDir, 'README.md'), 'utf8')
  const linked = new Set(
    [...readme.matchAll(/\]\(\.\/([^)#]+\.md)\)/g)].map((match) => match[1]).filter((file) => file !== 'README.md'),
  )

  for (const file of featureFiles) {
    assert.ok(
      linked.has(file),
      `features/${file} is not in the index. Add "- [<title>](./${file}) covers ..." to the Features list of features/README.md.`,
    )
  }
  for (const file of linked) {
    assert.ok(
      featureFiles.includes(file),
      `features/README.md links ./${file}, but features/${file} does not exist. Correct the link or add the feature file.`,
    )
  }
})

test('each feature file has a recipe at the same path, and each recipe has a feature file', () => {
  const recipeFor = (file) => file.replace(/\.md$/, '.mjs')
  for (const file of featureFiles) {
    assert.ok(
      recipeFiles.includes(recipeFor(file)),
      `features/${file} has no recipe. Add recipes/${recipeFor(file)} that drives the entry points of the feature file.`,
    )
  }
  for (const recipe of recipeFiles) {
    const feature = recipe.replace(/\.mjs$/, '.md')
    assert.ok(
      featureFiles.includes(feature),
      `recipes/${recipe} has no feature file. Add features/${feature} with the four sections of the feature entry contract, or move the recipe to the path of its feature file.`,
    )
  }
})
