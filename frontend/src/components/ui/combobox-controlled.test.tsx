import { type ComboBoxProps, type Key } from 'react-aria-components'
import { useEffect, useState } from 'react'
import { afterEach, expect, onTestFinished, test, vi, type Mock } from 'vitest'
import { page, userEvent } from 'vitest/browser'
import { render } from 'vitest-browser-react'

import { Combobox, ComboboxContent, ComboboxInput, ComboboxItem, ComboboxList } from '@/components/ui/combobox'
import { Label } from '@/components/ui/label'
import { closeWithTheButton, expectListStaysClosed, opens } from '@/test/combobox'

afterEach(() => {
  vi.restoreAllMocks()
})

function ControlledFrameworkCombobox({
  onChange,
  showClear,
  outsideText,
  ...props
}: {
  onChange: (key: Key | null) => void
  showClear?: boolean
  outsideText?: string
} & Pick<ComboBoxProps<object>, 'menuTrigger' | 'onBlur' | 'onOpenChange'>) {
  const [value, setValue] = useState<Key | null>(null)
  const [inputValue, setInputValue] = useState('')
  const names = new Map([['vue', 'Vue'], ['vue-router', 'Vue Router']])

  return (
    <div style={{ height: '300vh' }}>
      <Combobox
        {...props}
        value={value}
        onChange={(key) => {
          onChange(key)
          setValue(key)
          setInputValue(key == null ? '' : (names.get(String(key)) ?? ''))
        }}
        inputValue={inputValue}
        onInputChange={setInputValue}
      >
        <Label>Framework</Label>
        <ComboboxInput showClear={showClear} />
        <ComboboxContent>
          <ComboboxList>
            <ComboboxItem id="vue">Vue</ComboboxItem>
            <ComboboxItem id="vue-router">Vue Router</ComboboxItem>
          </ComboboxList>
        </ComboboxContent>
      </Combobox>
      <input aria-label="Next field" />
      {outsideText && (
        // This button keeps the focus in the input, so the text changes with no blur.
        <button type="button" tabIndex={-1} onMouseDown={(e) => e.preventDefault()} onClick={() => setInputValue(outsideText)}>
          Set the text
        </button>
      )}
    </div>
  )
}

const setTextFromOutside = () => page.getByRole('button', { name: 'Set the text' }).click()

test('Tab in an open list picks the option with the typed text when the value and the text are controlled', async () => {
  const onChange = vi.fn()
  const screen = await render(<ControlledFrameworkCombobox onChange={onChange} />)
  const input = screen.getByRole('combobox', { name: 'Framework' })
  await input.click()
  await userEvent.keyboard('vue')
  await expect.element(page.getByRole('listbox')).toBeVisible()

  await userEvent.keyboard('{Tab}')

  await expect.element(screen.getByRole('textbox', { name: 'Next field' })).toHaveFocus()
  await expect.element(input).toHaveValue('Vue')
  expect(onChange.mock.calls).toEqual([['vue']])
})

/**
 * The exit is a plain `Animation` of .22 s, so CSS cannot lengthen it, and a slow click can return after it ended. This
 * pauses the exit when it starts, so the next key comes during the exit at each speed.
 */
function pauseTheExit() {
  const animations: Animation[] = []

  const observer = new MutationObserver((mutations) => {
    for (const { target } of mutations) {
      if (target instanceof Element && target.hasAttribute('data-exiting')) {
        for (const animation of target.getAnimations()) {
          animation.pause()
          animations.push(animation)
        }
      }
    }
  })

  observer.observe(document.body, { subtree: true, attributes: true, attributeFilter: ['data-exiting'] })
  onTestFinished(() => observer.disconnect())

  return {
    animations,
    finish() {
      observer.disconnect()
      animations.forEach((animation) => animation.finish())
    },
  }
}

const closeTheList = [
  ['a scroll of the page', async () => window.scrollBy(0, 200)],
  ['the button', () => page.getByRole('button', { name: /^Show suggestions/, includeHidden: true }).click()],
] as const

const keyTimes = [
  [
    'after its exit',
    async (close: () => Promise<void>) => {
      await close()
      await expect.element(page.getByRole('listbox')).not.toBeInTheDocument()

      return () => {}
    },
  ],
  [
    'during its exit',
    async (close: () => Promise<void>) => {
      const exit = pauseTheExit()
      await close()
      await expect.poll(() => exit.animations.length).toBeGreaterThan(0)

      return exit.finish
    },
  ],
] as const

const closedLists = closeTheList.flatMap(([closer, close]) =>
  keyTimes.map(([keyTime, closeForKey]) => [closer, keyTime, () => closeForKey(close)] as const),
)

test.each(closedLists)('Tab picks one time in a list that %s closed, %s, with controlled value and text', async (_, __, closeForKey) => {
  const onChange = vi.fn()
  const onOpenChange = vi.fn()
  const screen = await render(<ControlledFrameworkCombobox onChange={onChange} onOpenChange={onOpenChange} />)
  const input = screen.getByRole('combobox', { name: 'Framework' })
  await input.click()
  await userEvent.keyboard('vue')
  await expect.element(page.getByRole('listbox')).toBeVisible()
  const endExit = await closeForKey()
  onOpenChange.mockClear()

  await userEvent.keyboard('{Tab}')

  await expect.element(screen.getByRole('textbox', { name: 'Next field' })).toHaveFocus()
  await expect.element(input).toHaveValue('Vue')
  endExit()
  await expect.element(page.getByRole('listbox')).not.toBeInTheDocument()
  await expectListStaysClosed()
  expect(onChange.mock.calls).toEqual([['vue']])
  expect(opens(onOpenChange)).toEqual([])
})

function SelectedKeyFrameworkCombobox({ onChange }: { onChange: (key: Key | null) => void }) {
  const [selectedKey, setSelectedKey] = useState<Key | null>(null)
  const [inputValue, setInputValue] = useState('')
  const names = new Map([['vue', 'Vue'], ['vue-router', 'Vue Router']])

  return (
    <div style={{ height: '300vh' }}>
      <Combobox
        selectedKey={selectedKey}
        onSelectionChange={(key) => {
          onChange(key)
          setSelectedKey(key)
          setInputValue(key == null ? '' : (names.get(String(key)) ?? ''))
        }}
        inputValue={inputValue}
        onInputChange={setInputValue}
      >
        <Label>Framework</Label>
        <ComboboxInput />
        <ComboboxContent>
          <ComboboxList>
            <ComboboxItem id="vue">Vue</ComboboxItem>
            <ComboboxItem id="vue-router">Vue Router</ComboboxItem>
          </ComboboxList>
        </ComboboxContent>
      </Combobox>
      <input aria-label="Next field" />
    </div>
  )
}

test.each(closedLists)('Tab picks one time in a list that %s closed, %s, with a controlled selectedKey and text', async (_, __, closeForKey) => {
  const onChange = vi.fn()
  const screen = await render(<SelectedKeyFrameworkCombobox onChange={onChange} />)
  const input = screen.getByRole('combobox', { name: 'Framework' })
  await input.click()
  await userEvent.keyboard('vue')
  await expect.element(page.getByRole('listbox')).toBeVisible()
  const endExit = await closeForKey()

  await userEvent.keyboard('{Tab}')

  await expect.element(screen.getByRole('textbox', { name: 'Next field' })).toHaveFocus()
  await expect.element(input).toHaveValue('Vue')
  endExit()
  await expect.element(page.getByRole('listbox')).not.toBeInTheDocument()
  await expectListStaysClosed()
  expect(onChange.mock.calls).toEqual([['vue']])
})

function ValueOnlyFrameworkCombobox({ onInputChange }: { onInputChange: (text: string) => void }) {
  const [value, setValue] = useState<Key | null>(null)

  return (
    <div style={{ height: '300vh' }}>
      <Combobox value={value} onChange={setValue} onInputChange={onInputChange}>
        <Label>Framework</Label>
        <ComboboxInput showClear />
        <ComboboxContent>
          <ComboboxList>
            <ComboboxItem id="vue">Vue</ComboboxItem>
            <ComboboxItem id="vue-router">Vue Router</ComboboxItem>
          </ComboboxList>
        </ComboboxContent>
      </Combobox>
    </div>
  )
}

test('Clear of a Combobox with only a controlled value sends the empty text one time and opens the list', async () => {
  const onInputChange = vi.fn()
  const screen = await render(<ValueOnlyFrameworkCombobox onInputChange={onInputChange} />)
  const input = screen.getByRole('combobox', { name: 'Framework' })
  await input.click()
  await userEvent.keyboard('vue{ArrowDown}{Enter}')
  await expect.element(input).toHaveValue('Vue')
  await expect.element(page.getByRole('listbox')).not.toBeInTheDocument()
  onInputChange.mockClear()

  await page.getByRole('button', { name: 'Clear' }).click()

  await expect.element(input).toHaveValue('')
  await expect.element(page.getByRole('listbox')).toBeVisible()
  expect(onInputChange.mock.calls).toEqual([['']])
})

test.each(closedLists)('Enter picks and keeps closed a list that %s closed, %s, with controlled value and text', async (_, __, closeForKey) => {
  const onChange = vi.fn()
  const onOpenChange = vi.fn()
  const screen = await render(<ControlledFrameworkCombobox onChange={onChange} onOpenChange={onOpenChange} />)
  const input = screen.getByRole('combobox', { name: 'Framework' })
  await input.click()
  await userEvent.keyboard('vue')
  await expect.element(page.getByRole('listbox')).toBeVisible()
  const endExit = await closeForKey()
  onOpenChange.mockClear()

  await userEvent.keyboard('{Enter}')

  await expect.element(input).toHaveValue('Vue')
  endExit()
  await expect.element(page.getByRole('listbox')).not.toBeInTheDocument()
  await expectListStaysClosed()
  expect(onChange.mock.calls).toEqual([['vue']])
  expect(opens(onOpenChange)).toEqual([])
})

function LateTextFrameworkCombobox({
  onChange,
  onOpenChange,
  setTextLater,
}: {
  onChange: (key: Key | null) => void
  onOpenChange: (isOpen: boolean) => void
  setTextLater: (setText: () => void) => void
}) {
  const [value, setValue] = useState<Key | null>(null)
  const [inputValue, setInputValue] = useState('')
  useEffect(() => {
    if (value != null) {
      setTextLater(() => setInputValue('Vue'))
    }
  }, [value, setTextLater])

  return (
    <div style={{ height: '300vh' }}>
      <Combobox
        value={value}
        onChange={(key) => {
          onChange(key)
          setValue(key)
        }}
        inputValue={inputValue}
        onInputChange={setInputValue}
        onOpenChange={onOpenChange}
      >
        <Label>Framework</Label>
        <ComboboxInput />
        <ComboboxContent>
          <ComboboxList>
            <ComboboxItem id="vue">Vue</ComboboxItem>
            <ComboboxItem id="vue-router">Vue Router</ComboboxItem>
          </ComboboxList>
        </ComboboxContent>
      </Combobox>
      <input aria-label="Next field" />
    </div>
  )
}

const setTextInAnEffect = (setText: () => void) => setText()
const setTextInATimer = (setText: () => void) => void setTimeout(setText, 50)

const lateTextPicks = [
  ['an open list', 'an effect', async () => {}, setTextInAnEffect],
  ['an open list', 'a timer', async () => {}, setTextInATimer],
  ['a closed list', 'an effect', closeWithTheButton, setTextInAnEffect],
  ['a closed list', 'a timer', closeWithTheButton, setTextInATimer],
] as const

test.each(lateTextPicks)('Enter in %s keeps the list closed when the app sets the text in %s', async (_, __, closeOrNot, setTextLater) => {
  const onChange = vi.fn()
  const onOpenChange = vi.fn()
  const screen = await render(<LateTextFrameworkCombobox onChange={onChange} onOpenChange={onOpenChange} setTextLater={setTextLater} />)
  const input = screen.getByRole('combobox', { name: 'Framework' })
  await input.click()
  await userEvent.keyboard('vue')
  await expect.element(page.getByRole('listbox')).toBeVisible()
  await closeOrNot()
  onOpenChange.mockClear()

  await userEvent.keyboard('{Enter}')

  await expect.element(input).toHaveValue('Vue')
  await expect.element(page.getByRole('listbox')).not.toBeInTheDocument()
  await expectListStaysClosed()
  expect(onChange.mock.calls).toEqual([['vue']])
  expect(opens(onOpenChange)).toEqual([])
})

test('Tab in a closed list picks one time when the app sets the text in an effect', async () => {
  const onChange = vi.fn()
  const onOpenChange = vi.fn()
  const screen = await render(<LateTextFrameworkCombobox onChange={onChange} onOpenChange={onOpenChange} setTextLater={setTextInAnEffect} />)
  const input = screen.getByRole('combobox', { name: 'Framework' })
  await input.click()
  await userEvent.keyboard('vue')
  await expect.element(page.getByRole('listbox')).toBeVisible()
  await page.getByRole('button', { name: /^Show suggestions/, includeHidden: true }).click()
  await expect.element(page.getByRole('listbox')).not.toBeInTheDocument()
  onOpenChange.mockClear()

  await userEvent.keyboard('{Tab}')

  await expect.element(screen.getByRole('textbox', { name: 'Next field' })).toHaveFocus()
  await expect.element(input).toHaveValue('Vue')
  await expectListStaysClosed()
  expect(onChange.mock.calls).toEqual([['vue']])
  expect(opens(onOpenChange)).toEqual([])
})

test('the focus trigger of the app opens the list again when the focus comes back after a pick', async () => {
  const screen = await render(<ControlledFrameworkCombobox onChange={vi.fn()} menuTrigger="focus" />)
  const input = screen.getByRole('combobox', { name: 'Framework' })
  await input.click()
  await expect.element(page.getByRole('listbox')).toBeVisible()
  await userEvent.keyboard('vue')
  await page.getByRole('button', { name: /^Show suggestions/, includeHidden: true }).click()
  await expect.element(page.getByRole('listbox')).not.toBeInTheDocument()
  await userEvent.keyboard('{Enter}')
  await expect.element(input).toHaveValue('Vue')
  await expectListStaysClosed()
  await userEvent.keyboard('{Tab}')
  await expect.element(screen.getByRole('textbox', { name: 'Next field' })).toHaveFocus()

  await userEvent.keyboard('{Shift>}{Tab}{/Shift}')

  await expect.element(input).toHaveFocus()
  await expect.element(page.getByRole('listbox')).toBeVisible()
})

test('a blur of the input calls the onBlur of the app', async () => {
  const onBlur = vi.fn()
  const screen = await render(<ControlledFrameworkCombobox onChange={vi.fn()} onBlur={onBlur} />)
  await screen.getByRole('combobox', { name: 'Framework' }).click()

  await userEvent.keyboard('{Tab}')

  await expect.element(screen.getByRole('textbox', { name: 'Next field' })).toHaveFocus()
  expect(onBlur).toHaveBeenCalledOnce()
})

test('typing after Enter in a closed list opens the list when the value and the text are controlled', async () => {
  const screen = await render(<ControlledFrameworkCombobox onChange={vi.fn()} />)
  const input = screen.getByRole('combobox', { name: 'Framework' })
  await input.click()
  await userEvent.keyboard('vue')
  await expect.element(page.getByRole('listbox')).toBeVisible()
  await page.getByRole('button', { name: /^Show suggestions/, includeHidden: true }).click()
  await expect.element(page.getByRole('listbox')).not.toBeInTheDocument()
  await userEvent.keyboard('{Enter}')
  await expect.element(input).toHaveValue('Vue')

  await userEvent.keyboard('{Backspace}')

  await expect.element(page.getByRole('listbox')).toBeVisible()
})

async function pickWithEnterInAClosedList({ close = closeWithTheButton, onOpenChange }: { close?: () => Promise<void>; onOpenChange?: Mock } = {}) {
  const input = page.getByRole('combobox', { name: 'Framework' })
  await input.click()
  await userEvent.keyboard('vue')
  await expect.element(page.getByRole('listbox')).toBeVisible()
  await close()
  await expect.element(page.getByRole('listbox')).not.toBeInTheDocument()
  onOpenChange?.mockClear()
  await userEvent.keyboard('{Enter}')
  await expect.element(input).toHaveValue('Vue')

  return input
}

test.each([
  ['ArrowDown', () => userEvent.keyboard('{ArrowDown}')],
  ['the button', closeWithTheButton],
])('%s opens the list during the hold after a pick', async (_, open) => {
  await render(<ControlledFrameworkCombobox onChange={vi.fn()} />)
  await pickWithEnterInAClosedList()

  await open()

  await expect.element(page.getByRole('listbox')).toBeVisible()
})

test('time does not end the hold, and an outside text change keeps the list closed', async () => {
  vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] })
  onTestFinished(() => {
    vi.useRealTimers()
  })
  const onOpenChange = vi.fn()
  await render(<ControlledFrameworkCombobox onChange={vi.fn()} onOpenChange={onOpenChange} outsideText="Vue Router" />)
  const input = await pickWithEnterInAClosedList({ onOpenChange })

  vi.advanceTimersByTime(60_000)
  await expectListStaysClosed()
  await setTextFromOutside()

  await expect.element(input).toHaveValue('Vue Router')
  await expectListStaysClosed()
  expect(opens(onOpenChange)).toEqual([])

  await userEvent.keyboard('{Backspace}')

  await expect.element(page.getByRole('listbox')).toBeVisible()
})

test('an outside text change with no pick before it opens the list', async () => {
  const onChange = vi.fn()
  const screen = await render(<ControlledFrameworkCombobox onChange={onChange} outsideText="Vue" />)
  const input = screen.getByRole('combobox', { name: 'Framework' })
  await input.click()
  await userEvent.keyboard('no match{Enter}')
  await expect.element(input).toHaveValue('no match')

  await setTextFromOutside()

  await expect.element(page.getByRole('listbox')).toBeVisible()
  expect(onChange).not.toHaveBeenCalled()
})

test('Clear ends the hold, and the list opens', async () => {
  const onChange = vi.fn()
  await render(<ControlledFrameworkCombobox onChange={onChange} showClear />)
  // The Clear button takes the place of the trigger button, so a scroll closes the list.
  const input = await pickWithEnterInAClosedList({ close: async () => window.scrollBy(0, 200) })

  await page.getByRole('button', { name: 'Clear' }).click()

  await expect.element(input).toHaveValue('')
  await expect.element(page.getByRole('listbox')).toBeVisible()
  expect(onChange.mock.calls).toEqual([['vue'], [null]])
})
