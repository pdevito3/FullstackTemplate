import js from '@eslint/js'
import globals from 'globals'
import importX from 'eslint-plugin-import-x'
import reactHooks from 'eslint-plugin-react-hooks'
import reactRefresh from 'eslint-plugin-react-refresh'
import tseslint from 'typescript-eslint'
import ts from 'typescript'
import { builtinRules } from 'eslint/use-at-your-own-risk'
import antiSlop from './tools/eslint/anti-slop/index.ts'

// docs/frontend.md, section "Links": a link to a route takes typed `to` and `params`, and keeps the React Aria behavior.
const linkImports = [
  {
    name: 'react-aria-components',
    importNames: ['Link'],
    message: 'Use Link from @/components/ui/link. It takes typed `to` and `params`. The href of a React Aria Link is a string that TypeScript does not check.',
  },
  {
    name: '@animate-ui/react/primitives/react-aria',
    importNames: ['Link'],
    message: 'Use Link from @/components/ui/link. It takes typed `to` and `params`. The href of a React Aria Link is a string that TypeScript does not check.',
  },
  {
    name: '@tanstack/react-router',
    importNames: ['Link'],
    message: 'Use Link from @/components/ui/link. It has the React Aria focus and press behavior.',
  },
]

// The actions of a Playwright Page or Frame that take a selector string first. A Locator has the same actions with no selector.
const selectorActions = 'click|dblclick|fill|type|press|pressSequentially|check|uncheck|setChecked|hover|tap|focus|selectOption|setInputFiles|dispatchEvent|textContent|innerText|innerHTML|getAttribute|inputValue|isChecked|isDisabled|isEditable|isEnabled|isHidden|isVisible|waitForSelector|dragAndDrop'
export const stringSelectorMessage = 'Do not give a selector string to an action. Find the element with getByRole or getByLabel in the *.locators.ts file of the feature, and call the action on that Locator.'
const stackSelectorMessage = 'Do not give a selector string to an action. Put a selector of the login page of an IdP in its e2e/idps/*.json file and call the action on page.locator(idp.<name>Selector). For the app or Swagger UI, find the element with getByRole or getByLabel and call the action on that Locator.'

const isPlaywright = (type, names) => {
  const symbol = type.getSymbol()
  return names.includes(symbol?.getName())
    && symbol.declarations?.some((declaration) => declaration.getSourceFile().fileName.includes('/playwright-core/'))
}

// An ElementHandle has the other actions with no selector, and its waitForSelector takes one.
const takesSelector = (type, action) =>
  isPlaywright(type, ['Page', 'Frame']) || (action === 'waitForSelector' && isPlaywright(type, ['ElementHandle']))

export const noPageActionRule = {
  meta: {
    type: 'problem',
    schema: [{ type: 'string' }],
    defaultOptions: [stringSelectorMessage],
    messages: {
      selector: '{{message}}',
      any: 'This value has the type any, so the lint cannot check this call. Give the value its type, such as Page or Locator.',
    },
  },
  create(context) {
    const services = context.sourceCode.parserServices
    return {
      [`CallExpression > MemberExpression.callee[property.name=/^(${selectorActions})$/]`](callee) {
        const type = services.getTypeAtLocation(callee.object)
        if (type.flags & ts.TypeFlags.Any)
          context.report({ node: callee.parent, messageId: 'any' })
        else if ((type.isUnion() ? type.types : [type]).some((part) => takesSelector(part, callee.property.name)))
          context.report({ node: callee.parent, messageId: 'selector', data: { message: context.options[0] } })
      },
    }
  },
}

// docs/frontend/testing.md, section "Locators, tasks, and specs".
const waitMethods = /^waitFor(Response|Request|Event)$/
export const lateWaitMessage = 'This wait starts after the action before it, so it misses an answer or an event that came first. Arm the wait before the action, and await it after the action: `const answer = answered(...)`, then the action, then `await answer`.'

export const armWaitFirstRule = {
  meta: { type: 'problem', schema: [], messages: { late: lateWaitMessage } },
  create(context) {
    const services = context.sourceCode.parserServices
    const checker = services.program.getTypeChecker()
    const isWaitMethod = (callee) => callee.type === 'MemberExpression' && waitMethods.test(callee.property.name)
    const isAllOfWaits = (node) => {
      const { callee, arguments: [list] } = node
      return callee.type === 'MemberExpression' && callee.object.name === 'Promise' && callee.property.name === 'all'
        && list?.type === 'ArrayExpression' && list.elements.length > 0 && list.elements.every(isWait)
    }
    const armsItsOwnWait = (callee) => {
      let symbol = checker.getSymbolAtLocation(services.esTreeNodeToTSNodeMap.get(callee.type === 'MemberExpression' ? callee.property : callee))
      if (symbol && symbol.flags & ts.SymbolFlags.Alias)
        symbol = checker.getAliasedSymbol(symbol)
      const declaration = symbol?.declarations?.[0]
      const fn = declaration && ts.isVariableDeclaration(declaration) ? declaration.initializer : declaration
      return Boolean(fn && ts.isFunctionLike(fn) && fn.modifiers?.some((modifier) => modifier.kind === ts.SyntaxKind.AsyncKeyword))
    }
    const givesPlaywrightAnswer = (node) => {
      const type = services.getTypeAtLocation(node)
      const answer = checker.getAwaitedType(type)
      return answer !== undefined && answer !== type && isPlaywright(answer, ['Response', 'Request'])
    }
    function isWait(node) {
      if (node?.type !== 'CallExpression')
        return false
      if (isAllOfWaits(node) || isWaitMethod(node.callee))
        return true
      return !armsItsOwnWait(node.callee) && givesPlaywrightAnswer(node)
    }
    const awaitedByNextStatement = (declaration, name) => {
      const body = declaration.parent.body
      const next = Array.isArray(body) ? body[body.indexOf(declaration) + 1] : undefined
      const value = next?.type === 'ExpressionStatement'
        ? next.expression
        : next?.type === 'VariableDeclaration' && next.declarations.length === 1 ? next.declarations[0].init : null
      return value?.type === 'AwaitExpression' && value.argument.type === 'Identifier' && value.argument.name === name
    }
    return {
      AwaitExpression(node) {
        if (isWait(node.argument))
          context.report({ node, messageId: 'late' })
      },
      'VariableDeclaration > VariableDeclarator'(node) {
        if (node.id.type === 'Identifier' && isWait(node.init) && awaitedByNextStatement(node.parent, node.id.name))
          context.report({ node, messageId: 'late' })
      },
    }
  },
}

const within = (inner, outer) => inner.range[0] >= outer.range[0] && inner.range[1] <= outer.range[1]

const referencesIn = (sourceCode, node) => {
  const found = []
  const visit = (scope) => {
    found.push(...scope.references.filter((ref) => !ref.isTypeReference && within(ref.identifier, node)))
    scope.childScopes.forEach(visit)
  }
  visit(sourceCode.getScope(node))
  return found
}

const resolve = (scope, name) => {
  for (let at = scope; at; at = at.upper) {
    const variable = at.set.get(name)
    if (variable)
      return variable
  }
  return null
}

const isLocal = (variable) => variable && !['module', 'global'].includes(variable.scope.type)

const initOf = (variable) => {
  const def = variable.defs[0]
  return def?.type === 'Variable' ? def.node.init : null
}

const callWrappers = ['MemberExpression', 'ChainExpression', 'TSNonNullExpression', 'AwaitExpression']

const hookCalledBy = (init) => {
  let node = init
  while (node && callWrappers.includes(node.type))
    node = node.object ?? node.expression ?? node.argument
  return node?.type === 'CallExpression' && node.callee.type === 'Identifier' && /^use[A-Z]/.test(node.callee.name)
    ? node.callee.name
    : null
}

const fieldOfCall = (init) => {
  let node = init
  let field = null
  while (node && callWrappers.includes(node.type)) {
    if (node.type === 'MemberExpression')
      field = node.computed ? null : node.property.name
    node = node.object ?? node.expression ?? node.argument
  }
  return field
}

const isFirstValueName = (name) => /^(initial|default)([A-Z]|$)/.test(name)
const ownStateHooks = new Set(['useState', 'useReducer', 'useRef', 'useId'])

const copiedRoots = (node) => {
  switch (node?.type) {
    case 'Identifier':
      return [node]
    case 'MemberExpression':
      return copiedRoots(node.object)
    case 'ChainExpression':
    case 'TSNonNullExpression':
    case 'TSAsExpression':
    case 'TSSatisfiesExpression':
      return copiedRoots(node.expression)
    case 'LogicalExpression':
      return [...copiedRoots(node.left), ...copiedRoots(node.right)]
    case 'ConditionalExpression':
      return [...copiedRoots(node.consequent), ...copiedRoots(node.alternate)]
    case 'ArrowFunctionExpression':
      return node.body.type === 'BlockStatement' ? [] : copiedRoots(node.body)
    default:
      return []
  }
}

const firstValueAdvice = 'If {{source}} is only the first value and the user owns the state from then on, name it initialX or defaultX.'
const timerCalls = new Set(['setTimeout', 'setInterval', 'requestAnimationFrame'])

const functionNameOf = (fn) => fn.id?.name ?? (fn.parent.type === 'VariableDeclarator' ? fn.parent.id.name : null)

// A hook result is server data only through its `data`, so `const { data } = useRecord(id)` is a copy source and
// `useIsMobile()` or `query.isSuccess` is not.
const takesQueryData = (variable, property) => {
  const { id } = variable.defs[0].node
  if (id.type === 'Identifier')
    return (fieldOfCall(initOf(variable)) ?? property) === 'data'
  const field = id.type === 'ObjectPattern' && id.properties.find((p) => p.type === 'Property'
    && (p.value.type === 'AssignmentPattern' ? p.value.left : p.value) === variable.identifiers[0])
  return Boolean(field) && !field.computed && field.key.name === 'data'
}

export const noCopiedStateRule = {
  meta: {
    type: 'problem',
    schema: [],
    messages: {
      prop: `This state copies {{source}}, so it keeps the old value after {{source}} changes. Read the value where you use it (docs/frontend/server-state.md, rule 2). Give server data to a form in defaultValues. ${firstValueAdvice.replace('name it', 'name the prop')}`,
      argument: `This state copies {{source}}, so it keeps the old value after {{source}} changes. Read the value where you use it (docs/frontend/server-state.md, rule 2). ${firstValueAdvice.replace('name it', 'name the argument')}`,
      query: 'This state copies {{source}}, so it keeps the old value after the query reads the record again. Read the value where you use it (docs/frontend/server-state.md, rule 2). Give server data to a form in defaultValues.',
    },
  },
  create(context) {
    const { sourceCode } = context
    const sourceOf = (identifier, seen) => {
      const variable = resolve(sourceCode.getScope(identifier), identifier.name)
      if (!isLocal(variable) || seen.has(variable))
        return null
      seen.add(variable)
      const { parent } = identifier
      const property = parent.type === 'MemberExpression' && parent.object === identifier && !parent.computed ? parent.property.name : null
      const isParameter = variable.defs[0]?.type === 'Parameter'
      const init = initOf(variable)
      if ((isParameter && isFirstValueName(variable.name)) || (property && isFirstValueName(property)))
        return null
      if (isParameter)
        return /^use[A-Z]/.test(functionNameOf(variable.scope.block) ?? '')
          ? { kind: 'argument', label: `the argument \`${variable.name}\`` }
          : { kind: 'prop', label: `the prop \`${variable.name}\`` }
      const hook = init && hookCalledBy(init)
      if (hook)
        return ownStateHooks.has(hook) || !takesQueryData(variable, property) ? null : { kind: 'query', label: `the result of \`${hook}\`` }
      return copiedRoots(init).map((root) => sourceOf(root, seen)).find(Boolean) ?? null
    }

    const functionOf = (node) => {
      let parent = node.parent
      while (parent && !['FunctionDeclaration', 'FunctionExpression', 'ArrowFunctionExpression'].includes(parent.type))
        parent = parent.parent
      return parent
    }
    const isTimerCallback = (fn) => fn?.parent.type === 'CallExpression' && fn.parent.arguments.includes(fn)
      && timerCalls.has(fn.parent.callee.name ?? fn.parent.callee.property?.name)
    const sourceOfValue = (node) => copiedRoots(node).map((root) => sourceOf(root, new Set())).find(Boolean)
    const readsSource = (node, source) => Boolean(node)
      && referencesIn(sourceCode, node).some((ref) => sourceOf(ref.identifier, new Set())?.label === source.label)
    // The render sets the state again from its source (client-state.md, "Effects"), or a timer sets it later, as a
    // debounce does. An effect that sets it at once is the copy that this rule reports.
    const setsAgain = (node, source) => {
      const setter = node.parent.type === 'VariableDeclarator' && node.parent.id.type === 'ArrayPattern' ? node.parent.id.elements[1] : null
      const variable = setter?.type === 'Identifier' && resolve(sourceCode.getScope(setter), setter.name)
      return Boolean(variable) && variable.references.some(({ identifier }) => {
        const call = identifier.parent
        const fn = call.type === 'CallExpression' && call.callee === identifier && functionOf(call)
        return Boolean(fn) && (fn === functionOf(node) || isTimerCallback(fn)) && readsSource(call.arguments[0], source)
      })
    }

    return {
      "CallExpression:matches([callee.name='useState'], [callee.property.name='useState'])"(node) {
        const source = sourceOfValue(node.arguments[0])
        if (source && !setsAgain(node, source))
          context.report({ node, messageId: source.kind, data: { source: source.label } })
      },
    }
  },
}

const keyedQueryCalls = 'useQuery|useSuspenseQuery|useInfiniteQuery|useSuspenseInfiniteQuery|queryOptions|infiniteQueryOptions|fetchQuery|prefetchQuery|ensureQueryData|fetchInfiniteQuery|prefetchInfiniteQuery'

const isInClientOptions = (identifier, queryFn) => {
  for (let node = identifier.parent; node && node !== queryFn; node = node.parent)
    if (node.type === 'Property' && !node.computed && node.key.name === 'options')
      return true
  return false
}

const isConstant = (node) => node?.type === 'Literal' || (node?.type === 'TemplateLiteral' && node.expressions.length === 0)
  || (node?.type === 'UnaryExpression' && isConstant(node.argument))

const isValue = (variable) => {
  const def = variable.defs[0]
  if (!def || ['FunctionName', 'ImportBinding', 'ClassName'].includes(def.type))
    return false
  const init = initOf(variable)
  if (def.parent?.kind === 'const' && def.node.id.type === 'Identifier' && isConstant(init))
    return false
  return !(init && (['ArrowFunctionExpression', 'FunctionExpression'].includes(init.type) || hookCalledBy(init) === 'useQueryClient'))
}

const fieldsRead = (identifier) => {
  const fields = []
  for (let node = identifier; ;) {
    const { parent } = node
    if (['TSNonNullExpression', 'ChainExpression'].includes(parent.type)) {
      node = parent
    } else if (parent.type === 'MemberExpression' && parent.object === node && !parent.computed
      && !(parent.parent.type === 'CallExpression' && parent.parent.callee === parent)) {
      fields.push(parent.property.name)
      node = parent
    } else {
      return fields
    }
  }
}

const readOf = (ref) => ({ variable: ref.resolved, fields: fieldsRead(ref.identifier) })
const covers = (key, read) => key.variable === read.variable && key.fields.every((field, i) => read.fields[i] === field)

export const queryKeyHasInputsRule = {
  meta: {
    type: 'problem',
    schema: [],
    messages: {
      missing: 'The query function reads `{{name}}`, but the query key does not have it, so two calls with another `{{name}}` share one cache entry. Put `{{name}}` in the key (docs/frontend/server-state.md, rule 3).',
    },
  },
  create(context) {
    const { sourceCode } = context
    const keyReads = (node) => {
      const reads = []
      const followed = new Set()
      const add = (ref) => {
        const variable = ref.resolved
        if (!isLocal(variable))
          return
        reads.push(readOf(ref))
        if (followed.has(variable))
          return
        followed.add(variable)
        const init = initOf(variable)
        if (init)
          referencesIn(sourceCode, init).forEach(add)
      }
      referencesIn(sourceCode, node).forEach(add)
      return reads
    }

    return {
      [`CallExpression:matches([callee.name=/^(${keyedQueryCalls})$/], [callee.property.name=/^(${keyedQueryCalls})$/]) > ObjectExpression.arguments:first-child`](options) {
        const property = (name) => options.properties.find((p) => p.type === 'Property' && !p.computed && p.key.name === name)?.value
        const queryKey = property('queryKey')
        const queryFn = property('queryFn')
        if (!queryKey || !queryFn || !['ArrowFunctionExpression', 'FunctionExpression'].includes(queryFn.type))
          return
        const inKey = keyReads(queryKey)
        const isInKey = (read) => inKey.some((key) => covers(key, read))
        const comesFromKey = (variable, path = []) => {
          const init = initOf(variable)
          if (!init || !['useMemo', 'useCallback', null].includes(hookCalledBy(init)) || path.includes(variable))
            return false
          const reads = referencesIn(sourceCode, init).filter((ref) => isLocal(ref.resolved) && isValue(ref.resolved)).map(readOf)
          return reads.length > 0 && reads.every((read) => isInKey(read) || comesFromKey(read.variable, [...path, variable]))
        }
        const reported = new Set()
        for (const ref of referencesIn(sourceCode, queryFn)) {
          const variable = ref.resolved
          if (!isLocal(variable) || within(variable.scope.block, queryFn) || !isValue(variable) || isInClientOptions(ref.identifier, queryFn))
            continue
          const read = readOf(ref)
          const name = [variable.name, ...read.fields].join('.')
          if (isInKey(read) || comesFromKey(variable) || reported.has(name))
            continue
          reported.add(name)
          context.report({ node: ref.identifier, messageId: 'missing', data: { name } })
        }
      },
    }
  },
}

export const keyHasEachParamRule = {
  meta: {
    type: 'problem',
    schema: [],
    messages: {
      whole: 'Put the parameter `{{name}}` in the key whole, as an item of the array that the key factory returns, such as `[..., {{name}}]`. Do not take it apart, read a field of it, copy it, spread it, or give it to a call. A key that has only a part of it can leave out a value of the request, so two pages or two dates share one cache entry (docs/frontend/server-state.md, rule 3).',
      pattern: 'Take this parameter whole, give it a name, and put it in the key as an item of the array that the key factory returns, such as `(params: ListParams) => [..., params]`. A pattern, a default, or a rest element can leave out a value of the request, so two pages or two dates share one cache entry (docs/frontend/server-state.md, rule 3).',
    },
  },
  create(context) {
    const { sourceCode } = context
    const returnsOf = new Map()
    const unwrap = (node) => ['TSAsExpression', 'TSSatisfiesExpression'].includes(node?.type) ? unwrap(node.expression) : node
    const ownerOf = (node) => node.type.endsWith('FunctionExpression') || node.type === 'FunctionDeclaration' ? node : ownerOf(node.parent)
    return {
      ReturnStatement(node) {
        const fn = ownerOf(node.parent)
        returnsOf.set(fn, [...(returnsOf.get(fn) ?? []), unwrap(node.argument)])
      },
      ':function:exit'(fn) {
        const keys = fn.body.type === 'BlockStatement' ? returnsOf.get(fn) ?? [] : [unwrap(fn.body)]
        for (const param of fn.params) {
          if (param.type !== 'Identifier') {
            context.report({ node: param, messageId: 'pattern' })
            continue
          }
          const uses = sourceCode.getDeclaredVariables(fn).find((v) => v.identifiers.includes(param)).references.map((r) => r.identifier)
          const inEachKey = keys.length > 0 && keys.every((key) => key?.type === 'ArrayExpression' && key.elements.some((item) => uses.includes(item)))
          if (!inEachKey || !uses.every((use) => keys.includes(use.parent)))
            context.report({ node: param, messageId: 'whole', data: { name: param.name } })
        }
      },
    }
  },
}

const generatedClientModule = /^@\/api\/generated[^/]*\/[^/]+\/clients\//

// docs/frontend/server-state.md: give the signal to the client, so that TanStack Query can cancel the request.
export const queryFnPassesSignalRule = {
  meta: {
    type: 'problem',
    schema: [],
    messages: {
      signal: 'Give the signal of the query to the client, so that TanStack Query can cancel the request: `queryFn: ({ signal }) => {{name}}({ ..., signal })`.',
      direct: 'Do not give the client itself as the query function. It takes the query context as its options. Write `queryFn: ({ signal }) => {{name}}({ ..., signal })`.',
    },
  },
  create(context) {
    const { sourceCode } = context
    const clientName = (identifier) => {
      const def = resolve(sourceCode.getScope(identifier), identifier.name)?.defs[0]
      return def?.type === 'ImportBinding' && generatedClientModule.test(def.parent.source.value) ? identifier.name : null
    }
    const passesSignal = (options) => options?.type === 'ObjectExpression'
      && options.properties.some((p) => p.type === 'SpreadElement' || (!p.computed && p.key.name === 'signal'))
    return {
      "Property[key.name='queryFn'] > Identifier.value"(node) {
        const name = clientName(node)
        if (name)
          context.report({ node, messageId: 'direct', data: { name } })
      },
      "Property[key.name='queryFn'] CallExpression[callee.type='Identifier']"(node) {
        const name = clientName(node.callee)
        if (name && !passesSignal(node.arguments[0]))
          context.report({ node, messageId: 'signal', data: { name } })
      },
    }
  },
}

export const serverStatePlugin = {
  rules: {
    'no-copied-state': noCopiedStateRule,
    'query-key-has-inputs': queryKeyHasInputsRule,
    'key-has-each-param': keyHasEachParamRule,
    'query-fn-passes-signal': queryFnPassesSignalRule,
  },
}

const selectorStringRule = (message) => ({
  selector: 'CallExpression[callee.property.name=/^\\$\\$?(eval)?$/]',
  message,
})

// docs/frontend/server-state.md, rule 7.
const queryErrorMessage = 'A failed refetch also sets isError, while the query still has the data of the last answer. Branch on isLoadingError to show the error in place of the data, so that a failed refetch keeps the page and the edits of the user.'
const readsIsError = ":matches(Identifier[name='isError'], :has(Identifier[name='isError']))"
export const queryErrorRules = [
  { selector: `:matches(IfStatement, ConditionalExpression):has(JSXElement, JSXFragment) > ${readsIsError}.test`, message: queryErrorMessage },
  { selector: `LogicalExpression:matches([right.type='JSXElement'], [right.type='JSXFragment']) > ${readsIsError}.left`, message: queryErrorMessage },
]

// docs/messages.md, rule 1: words made from a code, such as "Pago Pago" from Pacific/Pago_Pago, are not the words of the screen.
const codeToWordsMessage = 'Do not make words from a code (docs/messages.md, rule 1). Name a time zone with timeZoneLabel(zone) from @/lib/zoned-time. Give another code a property or a map with its words.'
export const codeToWordsRules = [
  {
    selector: "CallExpression[callee.property.name=/^replace(All)?$/]:matches([arguments.0.value='_'], [arguments.0.regex.pattern=/_/]):matches([arguments.1.value=' '], [arguments.1.quasis.0.value.cooked=' '][arguments.1.expressions.length=0])",
    message: codeToWordsMessage,
  },
  {
    selector: "CallExpression[callee.property.name='join'][arguments.0.value=' '][callee.object.callee.property.name='split'][callee.object.arguments.0.value='_']",
    message: codeToWordsMessage,
  },
]

const testOnlyRule = {
  selector: "MemberExpression[property.name='only']:matches([object.name='test'], [object.object.name='test'])",
  message: 'Remove test.only. CI runs each test.',
}

const externalPageFileRules = [selectorStringRule(stackSelectorMessage), testOnlyRule]

// docs/frontend/testing.md, section "Locators, tasks, and specs". Each message names the fix.
const testFileRules = [
  selectorStringRule(stringSelectorMessage),
  {
    selector: "CallExpression[callee.property.name='nth'], CallExpression[arguments.length=0][callee.property.name=/^(first|last)$/]",
    message: 'Do not find an element by its position. Give the element a role and a name in the app, and find it by them in the *.locators.ts file of the feature.',
  },
  {
    selector: "CallExpression[callee.property.name='waitForTimeout']",
    message: 'Do not wait for a time. In the *.tasks.ts file of the feature, wait for the response of the request, or let an expect retry until the state shows.',
  },
  {
    selector: "Property[key.name='waitUntil'][value.value='commit']",
    message: 'A navigation that waits only for the commit leaves the load of the app to the next expect, and its 5 s are too short on a slow machine. To open a URL that goes to the login, call openAndWaitForLogin(page, url) from @tests/support/answers. It waits for the answer of the login.',
  },
  {
    selector: "CallExpression > ObjectExpression > Property[key.name='timeout']",
    message: 'Do not set a timeout. A short one fails on a slow machine, and a long one guesses how slow the machine is. Wait for the event that ends the work: arm a wait for its answer before the action, or hold the answer with api.hold and answer it at the step that needs it.',
  },
]

const specFileRules = [
  {
    selector: 'CallExpression[callee.property.name=/^(locator|frameLocator|getBy(Role|Text|Label|Placeholder|AltText|Title|TestId))$/]',
    message: 'A spec does not know a selector. Move the selector to the *.locators.ts file of the feature, and read it through the page object of the feature.',
  },
  {
    selector: "CallExpression[callee.object.name='page'][callee.property.name=/^waitFor/]",
    message: 'A spec does not know a wait. Move the wait to a task in the *.tasks.ts file of the feature, and arm it before the action.',
  },
  {
    selector: "CallExpression[callee.name='setTimeout']",
    message: 'A spec does not wait for a time. Wait for a response or a state in a task in the *.tasks.ts file of the feature.',
  },
  testOnlyRule,
]

const failureTextOwner = 'Show failureText(error) from @/lib/request-failure. It gives the text for the kind of the failure: a refusal of the Server, no answer, a time limit, a fault of the Server, or a fault of the app.'
const failureTextMessages = {
  message: `Do not show the message of an error. It is for a developer, and it does not say why a request failed. ${failureTextOwner}`,
  problemText: `Do not show the detail or the title of a problem. The title of a 5xx is the default of ASP.NET, and its detail is for a developer (#474). ${failureTextOwner}`,
  newError: `Do not make an error to carry a text to the screen. Pass on the error that you caught. ${failureTextOwner} Write a title of your own next to it, such as "The invite did not load." Throw a new Error only for a fault in the code.`,
  rootError: `The root error of a form shows a failed submit. Give it the message failureText(error) from @/lib/request-failure. Put a rule of the form on its field.`,
}

const failureTextRule = {
  meta: { type: 'problem', schema: [], messages: failureTextMessages },
  create(context) {
    const services = context.sourceCode.parserServices
    const checker = services.program.getTypeChecker()
    const isError = (type) => {
      if (type.isTypeParameter())
        return isError(checker.getBaseConstraintOfType(type) ?? checker.getUnknownType())
      if (type.isUnion() || type.isIntersection())
        return type.types.some(isError)
      const declared = type.objectFlags & ts.ObjectFlags.Reference ? type.target : type
      const symbol = declared.getSymbol()
      if (symbol?.getName() === 'Error' && symbol.declarations?.some((d) => services.program.isSourceFileDefaultLibrary(d.getSourceFile())))
        return true
      return declared.isClassOrInterface() && checker.getBaseTypes(declared).some(isError)
    }
    const isRejection = (call) =>
      call.callee.type === 'Identifier' ? call.callee.name === 'reject' : call.callee.object?.name === 'Promise' && call.callee.property?.name === 'reject'
    const isThrown = (node) => {
      let child = node
      while (['ConditionalExpression', 'LogicalExpression', 'TSAsExpression', 'TSSatisfiesExpression'].includes(child.parent.type))
        child = child.parent
      return child.parent.type === 'ThrowStatement' || (child.parent.type === 'CallExpression' && child.parent.arguments.includes(child) && isRejection(child.parent))
    }
    const isProblemText = (symbol) =>
      symbol?.declarations?.some((d) => /\/api\/generated[^/]*\/models\/types\/(validation-)?problem-details\.ts$/.test(d.getSourceFile().fileName))
    const textOf = (node) =>
      node?.type === 'Literal' ? node.value : node?.type === 'TemplateLiteral' && node.expressions.length === 0 ? node.quasis[0].value.cooked : undefined
    return {
      "MemberExpression[computed=false][property.name='message']"(node) {
        if (isError(services.getTypeAtLocation(node.object)))
          context.report({ node, messageId: 'message' })
      },
      "ObjectPattern > Property[key.name='message']"(node) {
        const pattern = node.parent
        const source = pattern.parent.type === 'VariableDeclarator' && pattern.parent.init ? pattern.parent.init : pattern
        if (isError(services.getTypeAtLocation(source)))
          context.report({ node, messageId: 'message' })
      },
      "BinaryExpression[operator='in'][left.value='message'], :matches(TSAsExpression, TSTypeAssertion) > TSTypeLiteral > TSPropertySignature[key.name='message']"(node) {
        context.report({ node, messageId: 'message' })
      },
      "MemberExpression[property.name=/^(detail|title)$/], MemberExpression[property.value=/^(detail|title)$/]"(node) {
        if (isProblemText(checker.getSymbolAtLocation(services.esTreeNodeToTSNodeMap.get(node.property))))
          context.report({ node, messageId: 'problemText' })
      },
      "ObjectPattern > Property[key.name=/^(detail|title)$/]"(node) {
        const pattern = node.parent
        const source = pattern.parent.type === 'VariableDeclarator' && pattern.parent.init ? pattern.parent.init : pattern
        if (isProblemText(services.getTypeAtLocation(source).getProperty(node.key.name)))
          context.report({ node, messageId: 'problemText' })
      },
      ":matches(NewExpression, CallExpression)[callee.name='Error']"(node) {
        if (!isThrown(node))
          context.report({ node, messageId: 'newError' })
      },
      "CallExpression:matches([callee.name='setError'], [callee.property.name='setError'])"(node) {
        const name = textOf(node.arguments[0])
        if ((name !== 'root' && !name?.startsWith?.('root.')) || node.arguments[1]?.type !== 'ObjectExpression')
          return
        const message = node.arguments[1].properties.find((p) => p.type === 'Property' && (p.key.name ?? p.key.value) === 'message')
        if (message && (message.value.type !== 'CallExpression' || message.value.callee.name !== 'failureText'))
          context.report({ node: message.value, messageId: 'rootError' })
      },
    }
  },
}

export const antiSlopRules = {
  'anti-slop/no-accumulating-spread': 'error',
  'anti-slop/no-array-filter-map': 'error',
  'anti-slop/no-chained-type-assertions': 'error',
  'anti-slop/no-conditional-empty-object-spread': 'error',
  'anti-slop/no-known-value-widening': 'error',
  'anti-slop/no-module-mocking': 'error',
  'anti-slop/no-object-parameters': 'error',
  'anti-slop/no-reduce-accumulator-copy': 'error',
  'anti-slop/no-reflect-apply': 'error',
  'anti-slop/no-reflect-get': 'error',
  'anti-slop/no-shape-in-symbol-names': 'error',
  'anti-slop/no-runtime-typeof': ['error', { allowInTypeGuards: true }],
  'anti-slop/no-unknown-parameters': 'error',
  'anti-slop/no-unknown-returns': 'error',
  'anti-slop/no-unknown-type-aliases': 'error',
  'anti-slop/no-unsafe-dictionary-type': 'error',
  'anti-slop/no-widen-then-assert': 'error',
  'anti-slop/require-readable-spacing': 'error',
  'anti-slop/require-safety-comment-for-type-assertion': 'error',
}

// Each check below has a name of its own for no-restricted-syntax or no-restricted-imports. ESLint gives a file the
// options of the last block that sets a rule, so a check with its own name does not replace the list of another check.
const restrictedSyntax = builtinRules.get('no-restricted-syntax')
const restrictedImports = builtinRules.get('no-restricted-imports')

// docs/frontend/server-state.md: a generated client is called only in the hooks of src/domain/<area>/apis/.
const generatedClientRules = {
  patterns: [{
    group: ['@/api/generated*/*/clients/*', '@/lib/api-client'],
    message: 'Call a generated client only in a query or mutation hook in src/domain/<area>/apis/ (or src/examples/<area>/apis/), and import that hook here.',
  }],
}
const dtoTypeMessage = 'Do not write a DTO type by hand. Import the type that Kubb generates from @/api/generated*/<tag>/types. After a change to the Server API, run `pnpm generate:api`.'
export const dtoTypeRules = [
  { selector: 'TSInterfaceDeclaration[id.name=/Dto$/]', message: dtoTypeMessage },
  { selector: 'TSTypeAliasDeclaration[id.name=/Dto$/]', message: dtoTypeMessage },
]

// .agents/skills/writing-tests/SKILL.md: to prove that only N toasts show, read count() once.
const toastCountRules = [{
  selector: "CallExpression[callee.property.name='toHaveCount']:not([arguments.0.value=0])[callee.object.callee.name='expect']:matches([callee.object.arguments.0.property.name=/toasts?$/i], [callee.object.arguments.0.callee.property.name=/toasts?$/i])",
  message: 'toHaveCount retries, so it passes when a toast closes. To prove that only N toasts show, wait for the toast with toBeVisible, then read the count once: `expect(await at.toasts.count()).toBe(N)`.',
}]

// docs/frontend/testing.md, sections "Locators, tasks, and specs", "Selectors", "Builders", and the login.
const testSelectorRules = [{
  selector: "CallExpression[callee.property.name='locator'] > :matches(Literal.arguments:first-child:not([value=/^(\\[(data-[a-z-]+=\"[^\"]*\"|aria-current)\\])+$/]), TemplateLiteral.arguments:first-child:has(TemplateElement[value.raw=/(^|[\\s>+~,])[.#a-z]|xpath=|^\\u002F\\u002F/]))",
  message: 'Do not find an element by a CSS class, a tag, a tag chain, or an XPath. Find it by its role and name with getByRole, or by getByLabel. If the element has no role or name, give it one in the app. An attribute selector such as [data-slot="card-title"] or [aria-current] is the last choice.',
}]
const taskSelectorRules = [{
  selector: 'CallExpression[callee.property.name=/^(locator|frameLocator|getBy(Role|Text|Label|Placeholder|AltText|Title|TestId))$/]',
  message: 'A task does not know a selector. Move the selector to the *.locators.ts file of the feature, and read it through `at`.',
}]
const loginUrlRules = [{
  selector: "CallExpression[callee.property.name='waitForURL'] :matches(Literal[value=/bff\\u002Flogin/], Literal[regex.pattern=/bff.*login/], TemplateElement[value.raw=/bff\\u002Flogin/])",
  message: 'Do not wait for the URL of the login. In a development build React StrictMode starts the login twice, and the first navigation can abort. Wait for the answer of /bff/login: call openAndWaitForLogin(page, url) from @tests/support/answers, or see submitAndGoToLogin in tests/features/invites/invites.tasks.ts.',
}]
const builderImportRules = {
  paths: ['@playwright/test', 'vitest', '@tests/support/fixtures'].map((name) => ({
    name,
    message: 'A builder imports nothing from Playwright or Vitest. It makes test data only, so the unit tests and the functional tests can both use it. Take the types from the generated client.',
  })),
}

// docs/frontend/code-style.md, sections "TypeScript", "React components", and "Files and imports".
export const codeStyleRules = [
  { selector: 'TSEnumDeclaration', message: 'Do not use an enum. Use a string union, and make a list of its options with `as const`.' },
  {
    selector: "CallExpression[callee.property.name='then']",
    message: 'Do not chain .then. Write an async function and await the promise.',
  },
  {
    selector: "ImportDeclaration[source.value='react'] > ImportSpecifier[imported.name='forwardRef'], MemberExpression[property.name='forwardRef']",
    message: 'React 19 passes ref as a prop. Take `ref` from the props, and do not use forwardRef.',
  },
]
const barrelRules = [{
  selector: 'ExportAllDeclaration, ExportNamedDeclaration[source]',
  message: 'Do not make a barrel file. Import from the file that has the code. An index.ts holds code or types of its own.',
}]
const kebabCaseName = /^[a-z0-9]+(-[a-z0-9]+)*(\.[a-z0-9]+(-[a-z0-9]+)*)*\.tsx?$/
// TanStack Router reads a prefix of a route file: $ for a path param, _ for a pathless route, and __root for the root.
const routeSegment = '-?(\\$[a-z][a-zA-Z0-9]*_?|\\$|\\{-\\$[a-z][a-zA-Z0-9]*\\}|(\\$|_{1,2})?[a-z0-9]+(-[a-z0-9]+)*_?)(\\[\\.\\][a-z0-9]+)*'
const routeFileName = new RegExp(`^${routeSegment}(\\.${routeSegment})*\\.tsx?$`)
const kebabCaseFileRule = {
  meta: { type: 'problem', schema: [], messages: { name: 'Name the file in kebab case, such as `user-card.tsx`: lowercase words joined by a dash.' } },
  create(context) {
    const path = context.filename.replaceAll('\\', '/')
    const name = path.slice(path.lastIndexOf('/') + 1)
    return {
      Program(node) {
        if (!(/(^|\/)src\/routes\//.test(path) ? routeFileName : kebabCaseName).test(name))
          context.report({ node, loc: { line: 1, column: 0 }, messageId: 'name' })
      },
    }
  },
}

// docs/frontend/server-state.md, rule 8: the SPA shows what the Server allows. It does not copy a permission check.
const permissionCheckMessage = 'Do not check a permission in the SPA. Show what the Server allows with allowedActions or a flag of the DTO. If the DTO does not have the answer, add it on the Server (rule 11 of docs/backend/dtos-and-mappings.md).'
export const permissionCheckRules = [
  {
    selector: "CallExpression[callee.property.name=/^(includes|has|indexOf)$/]:matches([callee.object.name=/^permissions$/i], [callee.object.property.name=/^permissions$/i])[arguments.0.type='Literal']",
    message: permissionCheckMessage,
  },
  {
    selector: "CallExpression[callee.property.name=/^(some|every|find|findIndex|filter)$/]:matches([callee.object.name=/^permissions$/i], [callee.object.property.name=/^permissions$/i])",
    message: permissionCheckMessage,
  },
]

// docs/frontend/server-state.md: the rules of a query and of a form.
const queryRules = [
  {
    selector: "Property[key.name='queryKey'] > ArrayExpression.value",
    message: 'Take the query key from the key factory of the feature, such as UserKeys.detail(id) in user.keys.ts, so that an invalidate finds each key.',
  },
  {
    selector: "CallExpression[callee.name=/^(use(Suspense)?InfiniteQuery|infiniteQueryOptions)$/] > ObjectExpression.arguments:first-child:not(:has(Property[key.name='select'] CallExpression[callee.name='uniqueById']))",
    message: 'Join the pages in select with uniqueById from @/lib/pagination. A row that the Server adds between two page loads shows on two pages, and a repeated key freezes a React Aria collection.',
  },
  {
    selector: "CallExpression[callee.property.name='fetchNextPage'] Property[key.name='cancelRefetch']",
    message: 'Call fetchNextPage() with no cancelRefetch. With cancelRefetch: false, a call while page 1 loads again does nothing, so the next page does not load.',
  },
  {
    selector: "CallExpression[callee.name='useForm'] > ObjectExpression > Property[key.name='values']",
    message: 'Give the server data to the form in defaultValues, not values. With values, a refetch puts the new version under the edits of the user, and the save overwrites a change that the user did not see.',
  },
]

// docs/frontend/server-state.md: the page leaves a deleted record before its detail query goes.
const removeQueriesRules = [{
  selector: "CallExpression[callee.property.name='removeQueries']",
  message: 'A mutation hook does not remove the detail query: the open page then reads the record again and shows a 404. Call leaveDeletedRecord from @/lib/leave-deleted-record in the onSuccess of mutate on the page.',
}]

// docs/frontend.md, sections "Bundle size", "Links", and "Forms": search params, links, and form limits come from the contract.
const searchParamRules = [{
  selector: ":matches(Property[key.name='validateSearch'], VariableDeclarator[id.name=/search(Schema|Params)$/i]) > CallExpression[callee.property.name='object'] > ObjectExpression.arguments:first-child > Property:not([value.callee.property.name='catch'][value.arguments.0.name='undefined'])",
  message: 'End each search param with .catch(undefined), so that a value that the contract refuses falls back to the default and the page still opens. Take the param schema from the contract, such as getUserListQueryPageNumberSchema.catch(undefined).',
}]
const contractRules = [
  {
    selector: "JSXAttribute[name.name=/^(to|href)$/] > JSXExpressionContainer > TemplateLiteral",
    message: 'Do not build the path as a string. TypeScript does not check it. Give the path of the route in `to` and its params in `params`: <Link to="/users/$id" params={{ id }}>.',
  },
  {
    selector: "CallExpression[callee.object.type='CallExpression'][callee.property.name='max'][arguments.0.type='Literal'], CallExpression[callee.object.type='CallExpression'][callee.property.name='min'][arguments.0.type='Literal']:not([arguments.0.value=1])",
    message: 'Do not copy a limit of the contract. Read it from the generated Zod schema with stringWithMaxLengthOf, maxLengthOf, minimumOf, or maximumOf from @/lib/api-contract. The Server counts code points, but .max() counts UTF-16 units.',
  },
]

// docs/frontend/code-style.md, "Dates and times", rule 4, and .agents/skills/writing-tests/SKILL.md: a date string is
// midnight UTC, and the UTC date is not the date of the place.
const dateStringRules = [{
  selector: "NewExpression[callee.name='Date'][arguments.length=1][arguments.0.value=/^\\d{4}-\\d{2}-\\d{2}$/], CallExpression[callee.object.name='Date'][callee.property.name='parse'][arguments.0.value=/^\\d{4}-\\d{2}-\\d{2}$/]",
  message: 'A date string is midnight UTC, which is the day before in a browser west of UTC. Show a date with no time with formatDate(parseDate(value), options) from @/lib/zoned-time.',
}]
const testTodayRules = [
  {
    selector: "NewExpression[callee.name='Date'][arguments.length=0]",
    message: 'Do not take the time from the clock of the machine. Set it with vi.useFakeTimers({ toFake: [\'Date\'] }) and vi.setSystemTime, and make the time from local parts, such as new Date(2026, 7, 15, 12).',
  },
  {
    selector: "CallExpression[callee.property.name=/^(slice|substring)$/][callee.object.callee.property.name='toISOString']",
    message: 'Do not take a date from the UTC date. From 00:00 UTC to local midnight in the Americas, it is one day after the local date. Make the date from local parts, or use todayAt(zone, now) from @/lib/zoned-time.',
  },
]

// docs/frontend/client-state.md and code-style.md: TanStack Query holds the server state, React holds the client state,
// and the UI is React Aria with the components of src/components/ui.
const libraryImports = {
  patterns: [
    {
      group: ['zustand', 'zustand/*', 'jotai', 'jotai/*', 'redux', '@reduxjs/toolkit', '@reduxjs/toolkit/*', 'react-redux', 'mobx', 'mobx-react*', 'valtio', 'valtio/*', 'recoil'],
      message: 'Do not add a global store. Keep server data in TanStack Query, and client state in useState, the URL, or a React context (docs/frontend/client-state.md).',
    },
    {
      group: ['@mui/*', 'antd', 'antd/*', '@chakra-ui/*'],
      message: 'Do not add a second UI library. Use the components of @/components/ui, which build on React Aria.',
    },
  ],
}

const guardedRules = /^(react-hooks\/|anti-slop\/|spa\/no-guard-disable$)/
const noGuardDisableRule = {
  meta: {
    type: 'problem',
    schema: [],
    messages: {
      disable: 'Do not turn off {{rule}}. Correct the cause of the error. For react-hooks/exhaustive-deps, give the effect each value that it reads, or move the work out of the effect (docs/frontend/client-state.md, "Effects").',
    },
  },
  create(context) {
    return {
      Program() {
        for (const comment of context.sourceCode.getAllComments()) {
          const directive = /^\s*eslint-disable(?:-next-line|-line)?(?:\s+([^]*?))?(?:\s+--[^]*)?\s*$/.exec(comment.value)
          const inlineConfig = /^\s*eslint\s+([^]*)$/.exec(comment.value)
          const rules = directive
            ? directive[1]?.split(',').map((rule) => rule.trim()).filter(Boolean) ?? []
            : [...(inlineConfig?.[1].matchAll(/["']?([\w@/-]+)["']?\s*:\s*\[?\s*(["']?)(off|0)\2(?![\w])/g) ?? [])].map((match) => match[1])
          if (!directive && rules.length === 0)
            continue
          for (const rule of rules.length === 0 ? ['all rules'] : rules.filter((name) => guardedRules.test(name)))
            context.report({ loc: comment.loc, messageId: 'disable', data: { rule: rule === 'all rules' ? 'all rules' : `the rule ${rule}` } })
        }
      },
    }
  },
}

// docs/frontend.md, section "Structure": the variants of components/ui live in *-variants.ts, and the hooks in use-*.ts.
const variantRules = [{
  selector: "CallExpression[callee.name='cva']:not(CallExpression[callee.name='withMergedClasses'] > CallExpression.arguments)",
  message: 'Wrap the cva call in withMergedClasses from @/lib/utils. Then a direct call, such as buttonVariants({ variant: "outline" }), merges a base class and a variant class for the same CSS property.',
}]
const variantImportRules = [{
  selector: "ImportDeclaration[source.value=/^@\\u002Fcomponents\\u002Fui\\u002F(?!use-)[^\\u002F]+$/]:not([source.value=/-variants$/]) > ImportSpecifier[imported.name=/(Variants$|^use[A-Z])/]",
  message: 'Import the variants from the *-variants.ts file and a hook from the use-*.ts file of the component, such as buttonVariants from @/components/ui/button-variants.',
}]

// .agents/skills/frontend-feature/SKILL.md: one encoder quotes the text of a QueryKit filter.
const queryKitTextRules = [{
  selector: "Literal[value=/@=\\*/], TemplateElement[value.raw=/@=\\*/]",
  message: 'Do not write a QueryKit contains filter by hand. A quote or a backslash in the text breaks it. Use containsText(field, text) from @/lib/querykit-text.',
}]

// .agents/skills/frontend-feature/SKILL.md: a table has a name, and a page does not move the focus when it opens.
const tableLabelRules = [{
  selector: "JSXOpeningElement[name.name='Table']:not(:has(JSXAttribute[name.name=/^aria-label(ledby)?$/], JSXSpreadAttribute))",
  message: 'Give the table a name with aria-label, such as <Table aria-label="Users">. A screen reader reads the name when the user moves to the table.',
}]
const autoFocusRules = [{
  selector: "JSXAttribute[name.name='autoFocus']:not(JSXElement[openingElement.name.name=/(Dialog|Drawer|Sheet|Popover)/] JSXAttribute)",
  message: 'Do not move the focus when a page opens. The root layout moves the focus to the heading of the page, so a screen reader starts at the top. Use autoFocus only for a field in a dialog.',
}]

// docs/frontend.md, section "Sessions", and docs/frontend/code-style.md, sections "Components" and "Styles".
const loginPageRules = [
  {
    selector: 'Literal[value=/^\\u002Fbff\\u002Flogin/], TemplateElement[value.raw=/^\\u002Fbff\\u002Flogin/]',
    message: 'Go to the login only through the functions of src/domain/auth/apis/auth-actions.ts. A page always has a session, so it has no login link.',
  },
  {
    selector: "JSXElement[openingElement.name.name=/^(Button|Link)$/] > JSXText[value=/^\\s*(log ?in|sign ?in)\\s*$/i]",
    message: 'Do not add a Login button or a signed-out state to a page. The root route sends a visitor with no session to the login before a page shows.',
  },
]
const componentRules = [
  {
    selector: "JSXOpeningElement[name.name='Button'] > JSXAttribute[name.name='onClick']",
    message: 'Use onPress on a React Aria Button, not onClick. onPress also takes a press of the keyboard and of a touch screen.',
  },
  {
    selector: "JSXOpeningElement[name.name='Button'] > JSXAttribute[name.name='disabled']",
    message: 'Use isDisabled on a React Aria Button, not disabled. For a button that becomes unavailable while it has the focus, use aria-disabled and ignore the press.',
  },
  {
    selector: "JSXOpeningElement[name.name=/Trigger$/] > JSXAttribute[name.name='render']",
    message: 'Do not use a render prop on a trigger. Put the trigger and its overlay as children of the trigger component, such as a Button and a DropdownMenu in a DropdownMenuTrigger.',
  },
]
const paletteColorRules = [{
  selector: "Literal[value=/(^|[\\s:])(bg|text|border|ring|fill|stroke)-((red|orange|amber|yellow|lime|green|emerald|teal|cyan|sky|blue|indigo|violet|purple|fuchsia|pink|rose|slate|gray|zinc|neutral|stone)-\\d|black\\b|white\\b)/], TemplateElement[value.raw=/(^|[\\s:])(bg|text|border|ring|fill|stroke)-((red|orange|amber|yellow|lime|green|emerald|teal|cyan|sky|blue|indigo|violet|purple|fuchsia|pink|rose|slate|gray|zinc|neutral|stone)-\\d|black\\b|white\\b)/]",
  message: 'Use a theme token, such as bg-muted, text-muted-foreground, or border-primary/20. The dark theme does not change a fixed palette color.',
}]
const toastImports = {
  paths: [
    { name: 'sonner', message: 'Show a toast with Notification.success, error, info, or warning from @/components/notification.' },
    { name: 'react-aria-components/Toast', message: 'Show a toast with Notification.success, error, info, or warning from @/components/notification.' },
    {
      name: 'react-aria-components',
      importNames: ['UNSTABLE_Toast', 'UNSTABLE_ToastContent', 'UNSTABLE_ToastQueue', 'UNSTABLE_ToastRegion'],
      message: 'Show a toast with Notification.success, error, info, or warning from @/components/notification.',
    },
  ],
}

export const spaChecksPlugin = {
  rules: {
    'generated-clients': restrictedImports,
    'dto-types': restrictedSyntax,
    'toast-count': restrictedSyntax,
    'test-selectors': restrictedSyntax,
    'task-selectors': restrictedSyntax,
    'login-url': restrictedSyntax,
    'builder-imports': restrictedImports,
    'code-style': restrictedSyntax,
    'no-barrel': restrictedSyntax,
    'kebab-case-file': kebabCaseFileRule,
    'permission-check': restrictedSyntax,
    'query-rules': restrictedSyntax,
    'remove-queries': restrictedSyntax,
    'search-params': restrictedSyntax,
    'contract-values': restrictedSyntax,
    'date-strings': restrictedSyntax,
    'test-today': restrictedSyntax,
    'library-imports': restrictedImports,
    'no-guard-disable': noGuardDisableRule,
    'variants': restrictedSyntax,
    'variant-imports': restrictedSyntax,
    'querykit-text': restrictedSyntax,
    'table-label': restrictedSyntax,
    'no-autofocus': restrictedSyntax,
    'login-page': restrictedSyntax,
    'components': restrictedSyntax,
    'palette-colors': restrictedSyntax,
    'toast-imports': restrictedImports,
  },
}

export default tseslint.config(
  // Kubb writes src/api/generated (and one sibling folder for each other API version). Run `pnpm generate:api` to change it.
  { ignores: ['dist', 'dist-functional', 'src/api/generated*', 'src/routeTree.gen.ts', 'tools/eslint/anti-slop/**'] },
  {
    // docs/frontend/client-state.md, "Effects": correct the cause of a react-hooks or an anti-slop error. Do not turn
    // the rule off.
    linterOptions: { reportUnusedDisableDirectives: 'error' },
    plugins: { spa: spaChecksPlugin },
    rules: { 'spa/no-guard-disable': 'error' },
  },
  {
    files: ['src/**/*.{ts,tsx}'],
    ignores: ['src/lib/request-failure.ts', 'src/**/*.test.{ts,tsx}', 'src/test/**'],
    languageOptions: { parserOptions: { projectService: true, tsconfigRootDir: import.meta.dirname } },
    plugins: { messages: { rules: { 'failure-text': failureTextRule } } },
    rules: { 'messages/failure-text': 'error' },
  },
  {
    extends: [js.configs.recommended, ...tseslint.configs.recommended],
    files: ['**/*.{ts,tsx}'],
    languageOptions: {
      ecmaVersion: 2020,
      globals: globals.browser,
    },
    plugins: {
      'react-hooks': reactHooks,
      'react-refresh': reactRefresh,
      'import-x': importX,
    },
    rules: {
      'react-hooks/rules-of-hooks': 'error',
      'react-hooks/exhaustive-deps': 'warn',
      // docs/frontend/client-state.md, "Calculate, do not store".
      'react-hooks/set-state-in-effect': 'error',
      'react-refresh/only-export-components': [
        'error',
        { allowConstantExport: true },
      ],
      // docs/frontend/code-style.md: packages first, then `@/` imports, then relative imports.
      'import-x/order': [
        'error',
        {
          groups: ['builtin', 'external', 'internal', ['parent', 'sibling', 'index']],
          pathGroups: [
            { pattern: '@/**', group: 'internal', patternOptions: { dot: true } },
            { pattern: '@tests/**', group: 'internal' },
          ],
          pathGroupsExcludedImportTypes: [],
          'newlines-between': 'ignore',
        },
      ],
      'no-restricted-imports': [
        'error',
        {
          paths: linkImports,
        },
      ],
    },
  },
  {
    files: ['**/*.{ts,tsx}'],
    plugins: { 'anti-slop': antiSlop },
    rules: antiSlopRules,
  },
  {
    files: ['**/*.{ts,tsx}'],
    rules: { 'max-lines': ['error', 1000] },
  },
  {
    files: ['**/*.{ts,tsx}'],
    plugins: { spa: spaChecksPlugin },
    rules: { 'spa/dto-types': ['error', ...dtoTypeRules] },
  },
  {
    files: ['src/**/*.{ts,tsx}'],
    rules: {
      '@typescript-eslint/consistent-type-definitions': ['error', 'interface'],
      '@typescript-eslint/consistent-type-imports': ['error', { fixStyle: 'inline-type-imports' }],
      'no-nested-ternary': 'error',
      'spa/code-style': ['error', ...codeStyleRules],
      'spa/kebab-case-file': 'error',
      'spa/library-imports': ['error', libraryImports],
      'spa/variant-imports': ['error', ...variantImportRules],
    },
  },
  {
    files: ['src/**/*.{ts,tsx}'],
    ignores: ['src/**/*.test.{ts,tsx}', 'src/test/**'],
    rules: {
      'spa/permission-check': ['error', ...permissionCheckRules],
      'spa/query-rules': ['error', ...queryRules],
      'server-state/query-fn-passes-signal': 'error',
    },
  },
  {
    // A .d.ts file declares the default export of a module that Vite loads, such as an SVG.
    files: ['src/**/*.{ts,tsx}'],
    ignores: ['src/**/*.d.ts'],
    rules: { 'import-x/no-default-export': 'error' },
  },
  {
    files: ['src/**/*.{ts,tsx}'],
    ignores: ['src/lib/api-contract.ts', 'src/**/*.test.{ts,tsx}', 'src/test/**'],
    rules: { 'spa/contract-values': ['error', ...contractRules] },
  },
  {
    files: ['src/**/*.{ts,tsx}'],
    ignores: ['src/lib/zoned-time.ts'],
    rules: { 'spa/date-strings': ['error', ...dateStringRules] },
  },
  {
    files: ['src/**/*.test.{ts,tsx}'],
    rules: { 'spa/test-today': ['error', ...testTodayRules] },
  },
  {
    files: ['src/routes/**/*.{ts,tsx}'],
    rules: { 'spa/search-params': ['error', ...searchParamRules] },
  },
  {
    files: ['src/**/*.{ts,tsx}'],
    ignores: ['src/lib/querykit-text.ts', 'src/components/filter-builder/**', 'src/**/*.test.{ts,tsx}'],
    rules: { 'spa/querykit-text': ['error', ...queryKitTextRules] },
  },
  {
    files: ['src/**/*.tsx'],
    ignores: ['src/components/ui/**', 'src/**/*.test.tsx'],
    rules: { 'spa/table-label': ['error', ...tableLabelRules] },
  },
  {
    files: ['src/**/*.{ts,tsx}'],
    ignores: ['src/**/*.test.{ts,tsx}', 'src/test/**'],
    rules: { 'spa/components': ['error', ...componentRules] },
  },
  {
    files: ['src/**/*.{ts,tsx}'],
    ignores: ['src/domain/auth/apis/auth-actions.ts', 'src/routes/__root.tsx', 'src/**/*.test.{ts,tsx}', 'src/test/**'],
    rules: { 'spa/login-page': ['error', ...loginPageRules] },
  },
  {
    files: ['src/**/*.{ts,tsx}'],
    ignores: ['src/components/ui/**', 'src/**/*.test.{ts,tsx}', 'src/test/**'],
    rules: { 'spa/palette-colors': ['error', ...paletteColorRules] },
  },
  {
    files: ['src/**/*.{ts,tsx}'],
    ignores: ['src/components/notification.ts', 'src/components/toaster.tsx', 'src/**/*.test.{ts,tsx}', 'src/test/**'],
    rules: { 'spa/toast-imports': ['error', toastImports] },
  },
  {
    files: ['src/routes/**/*.tsx'],
    rules: { 'spa/no-autofocus': ['error', ...autoFocusRules] },
  },
  {
    files: ['src/components/ui/*-variants.ts'],
    rules: { 'spa/variants': ['error', ...variantRules] },
  },
  {
    files: ['src/**/apis/**/*.{ts,tsx}'],
    ignores: ['src/**/*.test.{ts,tsx}'],
    rules: { 'spa/remove-queries': ['error', ...removeQueriesRules] },
  },
  {
    files: ['src/**/index.ts'],
    rules: { 'spa/no-barrel': ['error', ...barrelRules] },
  },
  {
    files: ['src/**/*.{ts,tsx}'],
    ignores: ['src/domain/*/apis/**', 'src/examples/*/apis/**', 'src/lib/**', 'src/main.tsx', 'src/**/*.test.{ts,tsx}', 'src/test/**'],
    rules: { 'spa/generated-clients': ['error', generatedClientRules] },
  },
  {
    files: ['src/**/*.{ts,tsx}'],
    plugins: { 'server-state': serverStatePlugin },
    rules: {
      'server-state/no-copied-state': 'error',
      'server-state/query-key-has-inputs': 'error',
    },
  },
  {
    files: ['src/**/*.keys.ts'],
    rules: { 'server-state/key-has-each-param': 'error' },
  },
  {
    // docs/frontend.md, section "Bundle size": the route code splitter keeps each import that the route options do not use
    // as an inline type import, such as `import { type Option } from '...'`. TypeScript keeps that line as an import with
    // side effects, so the module and each module that it imports load with the entry chunk.
    files: ['src/routes/**/*.{ts,tsx}'],
    rules: { 'import-x/consistent-type-specifier-style': ['error', 'prefer-top-level'] },
  },
  {
    // The router link builds on the React Aria Link.
    files: ['src/components/ui/link.tsx'],
    rules: { 'no-restricted-imports': 'off' },
  },
  {
    files: ['tests/**/*.ts', 'e2e/**/*.ts'],
    languageOptions: {
      parserOptions: { project: './tsconfig.tests.json', tsconfigRootDir: import.meta.dirname },
    },
    plugins: { playwright: { rules: { 'no-page-action': noPageActionRule, 'arm-wait-first': armWaitFirstRule } } },
    rules: { 'playwright/arm-wait-first': 'error' },
  },
  {
    files: ['tests/**/*.ts'],
    rules: {
      'spa/test-selectors': ['error', ...testSelectorRules],
      'spa/login-url': ['error', ...loginUrlRules],
      'playwright/no-page-action': ['error', stringSelectorMessage],
      'no-restricted-syntax': ['error', ...testFileRules],
    },
  },
  {
    files: ['e2e/**/*.ts'],
    rules: {
      'playwright/no-page-action': ['error', stackSelectorMessage],
      'no-restricted-syntax': ['error', ...externalPageFileRules],
    },
  },
  {
    files: ['tests/**/*.tasks.ts'],
    rules: { 'spa/task-selectors': ['error', ...taskSelectorRules] },
  },
  {
    files: ['tests/support/builders/**/*.ts'],
    rules: { 'spa/builder-imports': ['error', builderImportRules] },
  },
  {
    files: ['tests/**/*.spec.ts'],
    rules: {
      'spa/toast-count': ['error', ...toastCountRules],
      'no-restricted-syntax': ['error', ...testFileRules, ...specFileRules],
      'no-restricted-imports': [
        'error',
        {
          paths: [
            ...linkImports,
            {
              name: '@playwright/test',
              importNames: ['test', 'expect'],
              message: 'Import test and expect from @tests/support/fixtures. Its test fails on a request that no test mocked.',
            },
          ],
        },
      ],
    },
  },
  {
    // docs/frontend/code-style.md, section "Dates and times": the SPA shows and reads a time in the zone of its place,
    // through src/lib/zoned-time.ts. These APIs use the zone of the browser. A test sets its clock from local parts.
    files: ['src/**/*.{ts,tsx}'],
    ignores: ['src/lib/zoned-time.ts', 'src/**/*.test.{ts,tsx}'],
    rules: {
      'no-restricted-syntax': [
        'error',
        {
          selector: 'CallExpression[callee.property.name=/^toLocale(Date|Time)?String$/]',
          message: 'This uses the zone of the browser. Use formatInstant (a time of a place) or formatDate (a date with no time) from @/lib/zoned-time. For a number, use Intl.NumberFormat.',
        },
        {
          selector: "MemberExpression[object.name='Intl'][property.name='DateTimeFormat']",
          message: 'Use formatInstant (a time of a place) or formatDate (a date with no time) from @/lib/zoned-time. They set the zone.',
        },
        {
          selector: 'CallExpression[arguments.length=0][callee.property.name=/^get(FullYear|Month|Date|Day|Hours|Minutes|Seconds|TimezoneOffset)$/]',
          message: 'This reads the date or the time in the zone of the browser. Use wallClockAt(instant, zone) or todayAt(zone, now) from @/lib/zoned-time.',
        },
        {
          selector: 'CallExpression[callee.property.name=/^set(FullYear|Month|Date|Hours|Minutes|Seconds)$/]',
          message: 'This sets the date or the time in the zone of the browser. Use instantAt(wallClock, zone) from @/lib/zoned-time.',
        },
        {
          selector: "NewExpression[callee.name='Date'][arguments.length>1]",
          message: 'This makes a time in the zone of the browser. Use new CalendarDate(...) for a date, or instantAt(wallClock, zone) from @/lib/zoned-time for a time of a place.',
        },
        {
          selector: "ImportDeclaration[source.value='@internationalized/date'] > ImportSpecifier[imported.name=/^(getLocalTimeZone|today|now|DateFormatter)$/]",
          message: 'Use todayAt(zone, now) and browserTimeZone() from @/lib/zoned-time, and its formatters. Take the zone of the place, not of the browser.',
        },
        {
          selector: "ImportDeclaration[source.value=/^(react-aria|@react-aria\\u002Fi18n)(\\u002F|$)/] > ImportSpecifier[imported.name=/^(useDateFormatter|DateFormatter)$/]",
          message: 'The React Aria date formatter formats in the zone of the browser unless it is given one. Use formatInstant (a time of a place) or formatDate (a date with no time) from @/lib/zoned-time.',
        },
        {
          selector: 'ImportDeclaration[source.value=/^date-fns/]',
          message: 'date-fns formats in the zone of the browser. Use @/lib/zoned-time.',
        },
        ...queryErrorRules,
        ...codeToWordsRules,
      ],
    },
  },
  {
    // The zone helpers may use the zone of the browser, but they name a zone in words too.
    files: ['src/lib/zoned-time.ts'],
    rules: { 'no-restricted-syntax': ['error', ...codeToWordsRules] },
  },
)
