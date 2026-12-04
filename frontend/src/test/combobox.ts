import { expect, type Mock } from 'vitest'
import { page } from 'vitest/browser'

/** Nothing signals that a list will not open, so this looks at each frame for longer than the exit of .22 s. */
export async function expectListStaysClosed() {
  const end = performance.now() + 300

  while (performance.now() < end) {
    expect(page.getByRole('listbox').query()).toBeNull()
    await new Promise(requestAnimationFrame)
  }
}

export const opens = (onOpenChange: Mock) => onOpenChange.mock.calls.filter(([isOpen]) => isOpen)

export const closeWithTheButton = () =>
  page.getByRole('button', { name: /^Show suggestions/, includeHidden: true }).click()
