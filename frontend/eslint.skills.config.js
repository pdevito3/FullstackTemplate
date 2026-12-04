// Lints the code of the skills in .agents/skills. An agent copies a code sample of a skill, so the sample obeys the
// rules of src. Run it from the root of the repo: `pnpm lint` does. A sample is a part of a file, so only the rules
// that need no types and no other file apply.
import markdown from '@eslint/markdown'
import tseslint from 'typescript-eslint'
import { codeStyleRules, codeToWordsRules, dtoTypeRules, permissionCheckRules, queryErrorRules, spaChecksPlugin } from './eslint.config.js'

export default [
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
]
