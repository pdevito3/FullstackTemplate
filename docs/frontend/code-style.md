# Frontend code style

These rules apply to the TypeScript and React code in `frontend/src/`. `pnpm lint` and `tsc` (in `pnpm build`) enforce part of them.

## TypeScript

1. Do not use `any`. Use `unknown` and a type guard.
2. Use the generated types for API data, for example `UserDto` from `@/api/generated/models/types/user-dto`. Do not write a DTO type by hand. The one exception is a shared component for a DTO that no core endpoint returns, such as `components/attachments/`. Kubb writes the type only when an endpoint returns it, so the component declares the fields that it reads in an interface. The generated DTO of each use must fit that interface, so the build checks the two.
3. Use `interface` for an object shape. Use `type` for a union, a function type, or a computed type.
4. Use a string union, not an `enum`. Make a list of options with `as const`.
5. Give an explicit return type to each exported function, except a hook or a short arrow function.
6. Use `async` and `await`, not `.then` chains.
7. Use `import type` for an import that is only a type.
8. A file under `src/domain/` reads the answers of the Server and formats them. It does not decide a business rule. See rule 8 of [server-state.md](server-state.md#rules).

<!-- example:start -->
In the workshop example, a `Record` of a generated union maps each status to its badge variant: [`VARIANTS`](<../../frontend/src/examples/workshops/components/workshop-status-badge.tsx>).
<!-- example:end -->

```typescript
export const USER_ROLES = ['Admin', 'User'] as const
export type UserRole = (typeof USER_ROLES)[number]

function isUserDto(value: unknown): value is UserDto {
  return typeof value === 'object' && value !== null && 'id' in value
}
```

## React components

1. Write function components. Declare a `Props` interface.
2. Destructure the props in the signature, and put the default values there.
3. React 19 passes `ref` as a prop. Do not use `forwardRef`.
4. Name a handler prop `onX`. Name the handler inside the component `handleX`.
5. Use an early return for a loading, empty, or error state. Do not nest ternaries.

<!-- example:start -->
The workshop list returns early for its loading, error, and empty states: [`WorkshopRows`](<../../frontend/src/routes/(examples)/workshops/index.tsx>).
<!-- example:end -->
6. Load a heavy component or library with `lazy` or a dynamic `import()`. Do not do this for a component that the layout in `__root.tsx` renders, at start or later (such as the mobile sidebar sheet, which renders when the window becomes as narrow as a phone). The layout has no error boundary of its own. If the load fails, for example on a lost connection or for an old chunk after a deploy, the root error page "This page did not load" replaces the whole layout until a reload (#508). In a page, put a `CodeLoadBoundary` (`components/code-load-boundary.tsx`) around a `React.lazy` component, or the route error page replaces the whole page (#510). Show the error in place of the component, with a Try again button. `React.lazy` keeps a failed load, so the next try must render a new lazy component. `lazyControl` in `components/filter-builder/controls/lazy-control.tsx` does this for the date control of the filter builder.

```typescript
interface UserCardProps {
  user?: UserDto
  isCompact?: boolean
  onSelect: (userId: string) => void
}

export function UserCard({ user, isCompact = false, onSelect }: UserCardProps) {
  if (!user) {
    return <p>No user found.</p>
  }

  const handlePress = () => onSelect(user.id)

  return (
    <Button variant="ghost" onPress={handlePress}>
      {user.fullName}
      {!isCompact && <span>{user.email}</span>}
    </Button>
  )
}
```

## UI components

The components in `components/ui/` use React Aria Components (`react-aria-components`). They come from the shadcn `aria-nova` style. [Animate UI](https://animate-ui.com) animates some of them with Motion. The import source of the primitives shows which components are animated:

- The animated components import the primitives from `@animate-ui/react/primitives/react-aria`. This package re-exports React Aria and adds the animations. The animated components are `checkbox`, `collapsible`, `combobox`, `command`, `dialog`, `dropdown-menu`, `popover`, `responsive-dialog`, `select`, `sheet`, and `tooltip`.
- All other components import the primitives from `react-aria-components` directly.
- An animated component imports from `react-aria-components` what Animate UI does not re-export, for example `OverlayTriggerStateContext` in `select.tsx`.

1. Use a component from `components/ui/`. If it does not exist, add it with `pnpm dlx shadcn@latest add <name>`. Then run `pnpm dlx @animate-ui/cli@latest animate <name>`. If Animate UI has an animation for the component, import the primitives from `@animate-ui/react/primitives/react-aria`. If not, import them from `react-aria-components`. Do not add a second UI library.
2. Use the React Aria props: `onPress` (not `onClick`) and `isDisabled` (not `disabled`) on a `Button`. Use `onAction` on a menu item. A button that becomes unavailable while it has the focus, such as a pager button, uses `aria-disabled` and ignores the press, because a disabled button loses the focus to the body. Then move the focus to a control that still works, as `PagerButtons` in `components/ui/pager.tsx` moves it from Next to Previous on the last page.
3. Put the trigger and its overlay as children of the trigger component. For example, put a `Button` and a `DropdownMenu` in a `DropdownMenuTrigger`. Do not use a `render` prop.
4. Give a `Dialog` or a `Popover` a title or an `aria-label`. Give an icon-only `Button` an `aria-label`. Use a `Tooltip`, not the `title` attribute.
5. Use `Link` from `@/components/ui/link` for a link to a route, with `to` and `params`. See [Links](../frontend.md#links).
6. To show a toast, call `Notification.success`, `error`, `info`, or `warning` from `@/components/notification`.
7. After an action removes, hides, or disables the focused element, move the focus to a named target: the next row, the heading, or the trigger. Name the target in the code. For example, `filter-builder.tsx` moves the focus to `addFilterRef` when a filter, a group, or the Clear button goes away. If an answer of the Server removes the element after a time, move the focus only when it is on the body. Focus on another element is where the user went in that time, and the user can be typing there. See `NoTenantNotice`.

## Styles

1. Use Tailwind classes. Merge classes with `cn` from `@/lib/utils`.
2. Make component variants with `cva`. See `components/ui/button.tsx`.
3. Use the theme tokens, such as `bg-background` and `text-muted-foreground`. Do not use a fixed color, because the dark theme does not change it.
4. A table cell wraps its text. Give `whitespace-nowrap` to a cell that holds a code, a date, an amount, an email address, or a badge, so that only prose wraps.
5. Outside a table, each text that comes from data wraps or shows its full value on demand. A name or an email address can have no spaces, so give it `wrap-anywhere`, and give `min-w-0` to its flex item. A text that truncates is in a button or a link that shows the full value. The sweep of the verify skill finds the text that does not obey this rule.
   The shared components already wrap a long word: `PageHeading`, the title and the description of a dialog, a sheet, a drawer, a card, and a toast, a field description and a field error, the alerts, an option of a select or a combobox, a chip of a multi-select, and the upload hint of the Files section. `long-word.test.tsx` proves each one at 320 px. It also proves a part at 1280 px when the real layout of that part at 1280 px is too narrow for the long word, because only then can the case fail. When you add a shared component that shows data in a title or a short line, give it `wrap-anywhere` and add it to that test. Make sure that each case fails without the fix.

<!-- example:start -->
In `WorkshopRows` of the [workshop list](<../../frontend/src/routes/(examples)/workshops/index.tsx>), only the title wraps. The start, the capacity, and the status have `whitespace-nowrap`. A phone has no room for four columns, so there the title cell shows the start and the capacity under the title, and the table has only the title and the status.
<!-- example:end -->

## Dates and times

A time that belongs to a place, such as a clinic visit or the start of an event at a hall, shows and reads in the zone of the place. The user can be in another zone. The Server gives the zone as an IANA ID, as `TimeZoneId` holds it. See `ZonedDate` in [domain-entities.md](../backend/domain-entities.md). `src/lib/zoned-time.ts` is the SPA side of `TimeZoneId` and `ZonedDate`. Only that file reads the zone of the browser. `pnpm lint` refuses the common browser-zone APIs in all other files of `src/`, except the tests.

1. Read the zone of the place from its API field with `parseTimeZone`. It reads a System V ID such as `EST5EDT` as `America/New_York`, the place with the same rules from 1967 on, because WebKit does not know the ID. Use `browserTimeZone()` only for a time that belongs to the user, not to a place, or on a page with no place.
2. Take today at the place with `todayAt(zone, new Date())`, never from the UTC date or the browser date.
3. Show a time of a place with `formatInstant(instant, zone, options)`. Give `showZone: true` when the user can be in another zone than the place. In the repeated hour of a fall night, `formatInstant` adds the offset, for example `1:30 AM GMT-5`. To name the zone in a label or a message, use `timeZoneLabel(zone)`, for example "Eastern Time". Do not show the IANA ID, and do not make words from it. The lint fails on `replace('_', ' ')`, `replaceAll('_', ' ')`, and `split('_').join(' ')`. See rule 1 of [messages.md](../messages.md).
4. Show a date with no time, such as a `DateOnly`, with `formatDate(parseDate(value), options)`. Do not use `new Date('2026-03-14')`. It is midnight UTC, which is March 13 in a browser west of UTC.
5. Read a typed time of a place with `instantAt(wallClock, zone)`. It gives null for a time in a spring gap. Tell the user that the time does not exist with `springGapMessage(zone)`, the one message of this rule. Do not move it. For the first instant of a day, use `startOfDayAt(date, zone)`.
6. Give `timeZone` to `JollyCalendar`, `JollyRangeCalendar`, `JollyDatePicker`, and `JollyDateRangePicker` for a date of a place. They mark today at the place and open on the month of that day. The calendars also count the quick selects from it. Give `timeZone` to the `FilterConfig` of a date filter of a place. The control reads the typed times in that zone, and the label of its time input names the zone. An edited filter keeps the zone that it was picked in, and the label names that zone. A screen reader hears "Today" on the same day that the calendar marks. A date filter with no zone stores no zone. Its `datetime` is a wall clock time with no zone, so it takes each time, also a time that the clocks of the browser skip. Its other types read the time in the zone of the browser. `DateValue` keeps a `datetime` as a `CalendarDateTime` and each other type as a `Date`. Give a field the `dateType` `datetime` only when the Server stores it as a wall clock, a `DateTime` in a `timestamp without time zone` column. A `DateTime` has a `timestamp with time zone` column by default, and a value with no offset then fails the query. On a `DateTimeOffset`, QueryKit reads a value with no offset in the zone of the server process, and this includes the value of the type `date`. Each instant that the Server stores is a `DateTimeOffset`, so give an instant `datetimeUtc` or `datetimeOffset`. Give a `DateOnly` the type `date`.

```typescript
const zone = parseTimeZone(clinic.timeZone)
const startsAt = formatInstant(new Date(visit.startsAt), zone, { hour: 'numeric', minute: '2-digit', showZone: true })
```

## Files and imports

1. Name files in kebab case, for example `user-card.tsx`. Name components in PascalCase, and functions and variables in camelCase.
   Write each file of `src/` in TypeScript, as a `.ts` or `.tsx` file. Vite bundles a `.js`, `.jsx`, `.mjs`, `.cjs`, `.mts`, or `.cts` file too, but the lint rules read only `.ts` and `.tsx`, so `spa/typescript-file` refuses the other types.
2. Use named exports. A route file exports `Route`.
3. Do not make barrel files. A barrel file is an `index.ts` that only exports from other files. Import from the file that has the code. `types/index.ts` is correct, because it holds the types.
4. Use the `@/` alias for imports outside the current area. Use a relative import inside the area.
5. Keep each file at 1000 lines or less. The `max-lines` lint rule fails on a longer file. Split it by part. For example, `calendar.tsx` imports its zoom view from `calendar-zoom.tsx` and its date presets from `calendar-presets.ts`.
6. Order imports in this sequence: packages, `@/` imports, and relative imports.

```typescript
import { useQuery } from '@tanstack/react-query'

import { getCurrentUser } from '@/api/generated/users/clients/get-current-user'

import { UserKeys } from './user.keys'
```

## Lint guards

`pnpm lint` runs the rules of [anti-slop](https://github.com/dmmulroy/anti-slop) on each TypeScript file of `frontend/`, except two folders. The lint does not read the rules themselves in `tools/eslint/anti-slop/`, which keep the style of upstream. It also does not read the API folders that Kubb writes, `src/api/generated/` and `src/api/generated-v{n}/`. The repo owns a copy of the rules in `tools/eslint/anti-slop/`. Its `UPSTREAM.md` gives the upstream commit and each change from upstream. `antiSlopRules` in `eslint.config.js` lists the rules that are on. Each message of a rule names its fix. These rules ask for a form that the other sections do not give:

1. Parse data from outside at the boundary, with a zod schema or a type guard. A `typeof` check is correct only in a type guard, a function that returns `value is T`. Do not give the type `unknown` to a parameter, a return type, or a value of a `Record`. There are two exceptions. The value that a type guard checks can be `unknown`, as in `isUserDto` above. A caught error can be `unknown` when the name of the parameter is `cause`, as in `failureText(cause: unknown)`.
2. Do not widen a value that has a known type. Write `satisfies Record<K, V>`, not `: Record<string, V>`, so that the type keeps the keys of the literal. Give a returned object a named interface, not an inline object type.
3. Before each `as`, write a `// SAFETY:` comment that names the fact that makes the assertion true. A chain such as `as unknown as T` is not allowed.
4. Make one pass over an array. Write `flatMap`, not `filter` then `map`. In a `reduce` or a loop, add to the accumulator. Do not copy it with a spread.
5. Do not mock a module with `vi.mock`. Give the code a seam, such as a parameter, and pass the test double through it.
6. Put a blank line before a `return` and before and after a block. `eslint --fix` adds these lines.

To get a new upstream rule or fix, follow `references/update.md` of the upstream `install-anti-slop` skill. Then run `pnpm test`. It runs the upstream tests of each rule on ESLint.

## Comments

Give a JSDoc comment to each exported function that is not obvious. Add a comment where the code follows a business rule or does a thing that a reader does not expect. Do not describe what the code already says.
