// Run it from the root of the repo: `pnpm lint` does. A sample is a part of a file, so only the rules that need no
// types and no other file apply.
import markdown from '@eslint/markdown'
import tseslint from 'typescript-eslint'
import { codeStyleRules, codeToWordsRules, dtoTypeRules, permissionCheckRules, queryErrorRules, spaChecksPlugin } from './eslint.config.js'

// .agents/skills/verify-fullstack-template/SKILL.md, "Recipe rules" and "Selector rules".
const recipeRules = [
  {
    selector: "CallExpression[callee.property.name='waitForTimeout'], CallExpression[callee.name='setTimeout']",
    message: 'Do not wait a fixed time. Wait for a named ready state with expect(...): a heading, a row, a response, or a button that is enabled again.',
  },
  {
    selector: 'AwaitExpression > CallExpression[callee.property.name=/^waitFor(Response|Request|Event)$/]',
    message: 'This wait starts after the action before it, so it misses an answer that came first. Arm the wait before the action: `const answer = page.waitForResponse(...)`, then the action, then `await answer`.',
  },
  {
    selector: "CallExpression[callee.property.name='screenshot'] Property[key.name='fullPage'][value.value=true]",
    message: 'Do not take a full-page screenshot. The resize closes an open overlay. Call capture(name) of browse.mjs, which takes the screenshot and the ARIA snapshot.',
  },
  {
    selector: "CallExpression[callee.property.name=/^(first|last|nth)$/]:matches([callee.object.callee.property.name='locator'][callee.object.arguments.0.value=/\\btr\\b/], [callee.object.callee.property.name='getByRole'][callee.object.arguments.0.value=/^(row|option)$/])",
    message: 'Do not find a row or an option by its place. Other rows can come before it. Find it by a search, a filter, or an ID that the recipe made, such as getByRole("row").filter({ hasText: id }).',
  },
  {
    selector: "CallExpression[callee.property.name='locator'] > Literal.arguments:first-child[value=/(^|[\\s>+~,])[.#]|xpath=/]",
    message: 'Do not find an element by a CSS class, an ID, or an XPath. Use getByRole with the accessible name from the ARIA snapshot. If the element has no role, use a data-slot handle such as [data-slot="badge"].',
  },
  {
    selector: "Literal[value=/data-testid/], CallExpression[callee.property.name='getByTestId']",
    message: 'Do not find an element by data-testid. Use getByRole with the accessible name from the ARIA snapshot.',
  },
  {
    selector: "Literal[value=/^(Admin User|Test User)$/]",
    message: 'Do not write the name of a user. Compare the screen with the name that login() gives: `const { name } = await login()`.',
  },
  {
    selector: "NewExpression[callee.name='Date'][arguments.length=0]",
    message: 'Do not take today from the clock of the machine. Take it in the time zone of the data, or book data for a fixed day.',
  },
  {
    selector: "CallExpression[callee.property.name=/^toLocale(Date|Time)?String$/]:not(:has(Property[key.name='timeZone']))",
    message: 'This formats in the zone of the machine. Give the timeZone of the data in the options.',
  },
]

export default [
  {
    // A comment cannot turn a rule off, as in eslint.config.js.
    linterOptions: { noInlineConfig: true },
  },
  {
    files: ['.agents/skills/**/*.md'],
    plugins: { markdown },
    processor: 'markdown/markdown',
  },
  {
    files: ['.agents/skills/**/*.md/*.{ts,tsx}'],
    languageOptions: { parser: tseslint.parser, parserOptions: { ecmaFeatures: { jsx: true } } },
    plugins: { '@typescript-eslint': tseslint.plugin, spa: spaChecksPlugin },
    rules: {
      '@typescript-eslint/consistent-type-definitions': ['error', 'interface'],
      'no-nested-ternary': 'error',
      'spa/code-style': ['error', ...codeStyleRules],
      'spa/permission-check': ['error', ...permissionCheckRules],
      'spa/dto-types': ['error', ...dtoTypeRules],
      'no-restricted-syntax': ['error', ...queryErrorRules, ...codeToWordsRules],
    },
  },
  {
    files: ['.agents/skills/verify-fullstack-template/recipes/**/*.mjs'],
    rules: { 'no-restricted-syntax': ['error', ...recipeRules] },
  },
]
