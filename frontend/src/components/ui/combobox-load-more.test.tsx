import { Collection, type Key } from 'react-aria-components'
import { useState } from 'react'
import { afterEach, expect, onTestFinished, test, vi } from 'vitest'
import { page, userEvent } from 'vitest/browser'
import { render } from 'vitest-browser-react'

import {
  Combobox,
  ComboboxContent,
  ComboboxInput,
  ComboboxItem,
  ComboboxList,
  ComboboxLoadMore,
} from '@/components/ui/combobox'
import { closeWithTheButton, expectListStaysClosed, opens } from '@/test/combobox'
import { observersHaveRun } from '@/test/observers-have-run'

afterEach(() => {
  vi.restoreAllMocks()
})

function LoadMoreList({ finished, onLoadMore }: { finished: number; onLoadMore: () => void }) {
  const [asked, setAsked] = useState(0)

  return (
    <Combobox aria-label="Framework">
      <ComboboxInput />
      <ComboboxContent>
        <ComboboxList>
          <Collection items={[{ id: 'vue' }]}>{({ id }) => <ComboboxItem id={id}>Vue</ComboboxItem>}</Collection>
          <ComboboxLoadMore
            isLoading={asked > finished}
            isFailed={false}
            failedText="More frameworks did not load."
            onLoadMore={() => {
              onLoadMore()
              setAsked((count) => count + 1)
            }}
          />
        </ComboboxList>
      </ComboboxContent>
    </Combobox>
  )
}

test('ComboboxLoadMore asks for more one time while isLoading is true, and asks again after it', async () => {
  const onLoadMore = vi.fn()
  const screen = await render(<LoadMoreList finished={0} onLoadMore={onLoadMore} />)

  await userEvent.click(screen.getByRole('button', { name: /show suggestions/i }))
  await expect.element(screen.getByText('Loading more')).toBeVisible()
  await observersHaveRun()

  expect(onLoadMore).toHaveBeenCalledOnce()

  await screen.rerender(<LoadMoreList finished={1} onLoadMore={onLoadMore} />)

  await expect.poll(() => onLoadMore.mock.calls.length).toBe(2)
})

function FailedLoadMoreList({
  isLoading,
  onLoadMore,
  onChange,
  failedText = 'More frameworks did not load.',
}: {
  isLoading: boolean
  onLoadMore: () => void
  onChange?: (key: Key | null) => void
  failedText?: string
}) {
  return (
    // The items prop turns off the filter of React Aria, as in a picker that searches on the Server.
    <Combobox aria-label="Framework" items={[{ id: 'vue' }]} onChange={onChange}>
      <ComboboxInput />
      <ComboboxContent>
        <ComboboxList>
          <Collection items={[{ id: 'vue' }]}>{({ id }) => <ComboboxItem id={id}>Vue</ComboboxItem>}</Collection>
          <ComboboxLoadMore isLoading={isLoading} isFailed failedText={failedText} onLoadMore={onLoadMore} />
        </ComboboxList>
      </ComboboxContent>
    </Combobox>
  )
}

const failedRow = { name: 'More frameworks did not load. Try again' }

test('ComboboxLoadMore asks for nothing after a failure, and asks once for each Enter on its option', async () => {
  const onLoadMore = vi.fn()
  const onChange = vi.fn()
  const screen = await render(<FailedLoadMoreList isLoading={false} onLoadMore={onLoadMore} onChange={onChange} />)

  await userEvent.click(screen.getByRole('button', { name: /show suggestions/i }))
  await expect.element(screen.getByRole('option', failedRow)).toBeVisible()
  await observersHaveRun()
  expect(onLoadMore).not.toHaveBeenCalled()

  await userEvent.keyboard('{ArrowUp}{Enter}')

  expect(onLoadMore).toHaveBeenCalledOnce()
  expect(onChange).not.toHaveBeenCalled()
  await expect.element(screen.getByRole('option', failedRow)).toBeVisible()
})

test('ComboboxLoadMore asks for nothing on Enter on its option while the page loads again', async () => {
  const onLoadMore = vi.fn()
  const screen = await render(<FailedLoadMoreList isLoading onLoadMore={onLoadMore} />)

  await userEvent.click(screen.getByRole('button', { name: /show suggestions/i }))
  await expect.element(screen.getByRole('option', { name: 'Loading more' })).toBeVisible()
  await userEvent.keyboard('{ArrowUp}{Enter}')

  await expect.element(screen.getByRole('option', { name: 'Loading more' })).toBeVisible()
  expect(onLoadMore).not.toHaveBeenCalled()
})

test('ComboboxLoadMore tells a screen reader that the page failed and where to try again', async () => {
  await render(<FailedLoadMoreList isLoading={false} onLoadMore={vi.fn()} />)

  await expect
    .poll(() => document.querySelector('[data-live-announcer]')?.textContent)
    .toContain('More frameworks did not load. Go to the end of the list to try again.')
})

test('a press on the option of ComboboxLoadMore asks once and keeps the list open and the typed text', async () => {
  const onLoadMore = vi.fn()
  const screen = await render(<FailedLoadMoreList isLoading={false} onLoadMore={onLoadMore} />)
  const input = screen.getByRole('combobox', { name: 'Framework' })
  await userEvent.fill(input, 'Vue')
  await expect.element(screen.getByRole('option', failedRow)).toBeVisible()
  const content = document.querySelector<HTMLElement>('[data-slot="combobox-content"]')!
  await Promise.all(content.getAnimations().map((animation) => animation.finished))

  await screen.getByRole('option', failedRow).click()

  expect(onLoadMore).toHaveBeenCalledOnce()
  await expect.element(screen.getByRole('option', failedRow)).toBeVisible()
  await expect.element(input).toHaveValue('Vue')
})

function everyReadOfTheClockIsLater() {
  let now = Date.now()
  const clock = vi.spyOn(Date, 'now').mockImplementation(() => (now += 1000))
  onTestFinished(() => clock.mockRestore())
}

function stopTheClock() {
  // The clock stands still, so a slow machine cannot move a second press past the end of a double press.
  vi.useFakeTimers({ toFake: ['Date'] })
  onTestFinished(() => {
    vi.useRealTimers()
  })
}

async function renderFailedListInForm() {
  const onSubmit = vi.fn((e: React.FormEvent) => e.preventDefault())
  const onLoadMore = vi.fn()

  const screen = await render(
    <form onSubmit={onSubmit}>
      <FailedLoadMoreList isLoading={false} onLoadMore={onLoadMore} />
      <button type="submit">Save</button>
    </form>,
  )

  await userEvent.click(screen.getByRole('button', { name: /show suggestions/i }))
  await expect.element(screen.getByRole('option', failedRow)).toBeVisible()
  await userEvent.keyboard('{ArrowUp}')
  await expect.element(screen.getByRole('combobox', { name: 'Framework' })).toHaveAttribute('aria-activedescendant', screen.getByRole('option', failedRow).element().id)

  return { screen, onSubmit, onLoadMore }
}

test('Enter on the option of ComboboxLoadMore does not submit the form', async () => {
  const { onSubmit, onLoadMore } = await renderFailedListInForm()

  await userEvent.keyboard('{Enter}')

  expect(onLoadMore).toHaveBeenCalledOnce()
  expect(onSubmit).not.toHaveBeenCalled()
})

test('a held Enter on the option of ComboboxLoadMore asks once and does not submit the form', async () => {
  const { screen, onSubmit, onLoadMore } = await renderFailedListInForm()
  everyReadOfTheClockIsLater()

  await userEvent.keyboard('{Enter>5/}')

  expect(onLoadMore).toHaveBeenCalledOnce()
  expect(onSubmit).not.toHaveBeenCalled()
  await expect.element(screen.getByRole('option', failedRow)).toBeVisible()
})

test('a second Enter on the option of ComboboxLoadMore asks only after the time of a double press', async () => {
  stopTheClock()
  const { onLoadMore } = await renderFailedListInForm()

  await userEvent.keyboard('{Enter}{Enter}')
  expect(onLoadMore).toHaveBeenCalledOnce()

  vi.advanceTimersByTime(600)
  await userEvent.keyboard('{Enter}')
  expect(onLoadMore).toHaveBeenCalledTimes(2)
})

test('Enter submits the form just after a retry when the list has closed', async () => {
  stopTheClock()
  const { screen, onSubmit, onLoadMore } = await renderFailedListInForm()
  await userEvent.keyboard('{Enter}')
  expect(onLoadMore).toHaveBeenCalledOnce()

  window.dispatchEvent(new Event('scroll'))
  await expect.element(screen.getByRole('option', failedRow)).not.toBeInTheDocument()
  await userEvent.keyboard('{Enter}')

  expect(onLoadMore).toHaveBeenCalledOnce()
  expect(onSubmit).toHaveBeenCalledOnce()
})

test('only Enter on the option of ComboboxLoadMore asks for the page', async () => {
  const onLoadMore = vi.fn()
  const screen = await render(<FailedLoadMoreList isLoading={false} onLoadMore={onLoadMore} />)
  const input = screen.getByRole('combobox', { name: 'Framework' })
  await userEvent.click(screen.getByRole('button', { name: /show suggestions/i }))
  await expect.element(screen.getByRole('option', failedRow)).toBeVisible()
  await userEvent.keyboard('{ArrowUp}')
  await expect.element(input).toHaveAttribute('aria-activedescendant', screen.getByRole('option', failedRow).element().id)

  await userEvent.keyboard('{ArrowUp}')

  await expect.element(input).toHaveAttribute('aria-activedescendant', screen.getByRole('option', { name: 'Vue' }).element().id)
  expect(onLoadMore).not.toHaveBeenCalled()
})

test('ComboboxLoadMore tells a screen reader only when the page has failed, and not while it loads again', async () => {
  const failedText = 'More plugins did not load.'
  const announced = () => document.querySelector('[data-live-announcer]')?.textContent ?? ''
  const screen = await render(<FailedLoadMoreList isLoading onLoadMore={vi.fn()} failedText={failedText} />)
  await observersHaveRun()

  expect(announced()).not.toContain(failedText)

  await screen.rerender(<FailedLoadMoreList isLoading={false} onLoadMore={vi.fn()} failedText={failedText} />)

  await expect.poll(announced).toContain(failedText)
})

test('the option of ComboboxLoadMore stays the active option while the page loads again, with no failure color', async () => {
  const screen = await render(<FailedLoadMoreList isLoading={false} onLoadMore={vi.fn()} />)
  const input = screen.getByRole('combobox', { name: 'Framework' })
  await userEvent.click(screen.getByRole('button', { name: /show suggestions/i }))
  await expect.element(screen.getByRole('option', failedRow)).toBeVisible()
  await userEvent.keyboard('{ArrowUp}')
  await expect.element(screen.getByRole('option', failedRow)).toHaveClass('text-destructive')

  await screen.rerender(<FailedLoadMoreList isLoading onLoadMore={vi.fn()} />)

  const loading = screen.getByRole('option', { name: 'Loading more' })
  await expect.element(loading).toBeVisible()
  await expect.element(input).toHaveAttribute('aria-activedescendant', loading.element().id)
  await expect.element(loading).not.toHaveClass('text-destructive')
})

test('the option of ComboboxLoadMore adds no space to the list', async () => {
  const screen = await render(<FailedLoadMoreList isLoading={false} onLoadMore={vi.fn()} />)
  await userEvent.click(screen.getByRole('button', { name: /show suggestions/i }))
  await expect.element(screen.getByRole('option', failedRow)).toBeVisible()

  const list = screen.getByRole('listbox').element()

  expect(list.scrollHeight).toBe(list.clientHeight)
})

function ControlledFailedLoadMoreList({
  onChange,
  onLoadMore,
  onOpenChange,
}: {
  onChange: (key: Key | null) => void
  onLoadMore: () => void
  onOpenChange: (isOpen: boolean) => void
}) {
  const [value, setValue] = useState<Key | null>(null)
  const [inputValue, setInputValue] = useState('')

  return (
    <>
      <Combobox
        aria-label="Framework"
        items={[{ id: 'vue' }]}
        value={value}
        onChange={(key) => {
          onChange(key)
          setValue(key)
          setInputValue(key == null ? '' : 'Vue')
        }}
        inputValue={inputValue}
        onInputChange={setInputValue}
        onOpenChange={onOpenChange}
      >
        <ComboboxInput />
        <ComboboxContent>
          <ComboboxList>
            <Collection items={[{ id: 'vue' }]}>{({ id }) => <ComboboxItem id={id}>Vue</ComboboxItem>}</Collection>
            <ComboboxLoadMore isLoading={false} isFailed failedText="More frameworks did not load." onLoadMore={onLoadMore} />
          </ComboboxList>
        </ComboboxContent>
      </Combobox>
      <input aria-label="Next field" />
    </>
  )
}

async function renderFailedListWithTypedText() {
  const onChange = vi.fn()
  const onLoadMore = vi.fn()
  const onOpenChange = vi.fn()
  const screen = await render(<ControlledFailedLoadMoreList onChange={onChange} onLoadMore={onLoadMore} onOpenChange={onOpenChange} />)
  const input = screen.getByRole('combobox', { name: 'Framework' })
  await input.click()
  await userEvent.keyboard('vue')
  const row = screen.getByRole('option', failedRow)
  await expect.element(row).toBeVisible()

  return { screen, input, row, onChange, onLoadMore, onOpenChange }
}

const pickKeys = [
  ['Enter', '{Enter}'],
  ['Tab', '{Tab}'],
] as const

async function expectPickHoldsTheListClosed(key: string, { screen, input, onChange, onOpenChange }: Awaited<ReturnType<typeof renderFailedListWithTypedText>>) {
  await closeWithTheButton()
  await expect.element(page.getByRole('listbox')).not.toBeInTheDocument()
  onOpenChange.mockClear()

  await userEvent.keyboard(key)

  await expect.element(input).toHaveValue('Vue')
  await expectListStaysClosed()
  expect(onChange.mock.calls).toEqual([['vue']])
  expect(opens(onOpenChange)).toEqual([])

  if (key === '{Tab}') {
    await expect.element(screen.getByRole('textbox', { name: 'Next field' })).toHaveFocus()
  }
}

test.each(pickKeys)('after a retry by Enter and its double press guard, %s holds a pick', async (_, key) => {
  stopTheClock()
  const list = await renderFailedListWithTypedText()
  await userEvent.keyboard('{ArrowUp}')
  await expect.element(list.input).toHaveAttribute('aria-activedescendant', list.row.element().id)

  await userEvent.keyboard('{Enter}{Enter}')
  expect(list.onLoadMore).toHaveBeenCalledOnce()
  vi.advanceTimersByTime(600)
  await userEvent.keyboard('{Enter}')
  expect(list.onLoadMore).toHaveBeenCalledTimes(2)

  await expect.element(list.row).toBeVisible()
  await expect.element(list.input).toHaveValue('vue')
  expect(list.onChange).not.toHaveBeenCalled()
  await expectPickHoldsTheListClosed(key, list)
})

test.each(pickKeys)('after a retry by mouse and its double press guard, %s holds a pick', async (_, key) => {
  stopTheClock()
  const list = await renderFailedListWithTypedText()
  const content = document.querySelector<HTMLElement>('[data-slot="combobox-content"]')!
  await Promise.all(content.getAnimations().map((animation) => animation.finished))

  await list.row.click()
  await list.row.click()
  expect(list.onLoadMore).toHaveBeenCalledOnce()
  vi.advanceTimersByTime(600)
  await list.row.click()
  expect(list.onLoadMore).toHaveBeenCalledTimes(2)

  await expect.element(list.row).toBeVisible()
  await expect.element(list.input).toHaveValue('vue')
  expect(list.onChange).not.toHaveBeenCalled()
  await expectPickHoldsTheListClosed(key, list)
})

test('during the hold, ArrowDown opens the list, and Enter on the failed row asks once', async () => {
  const list = await renderFailedListWithTypedText()
  await closeWithTheButton()
  await expect.element(page.getByRole('listbox')).not.toBeInTheDocument()
  await userEvent.keyboard('{Enter}')
  await expect.element(list.input).toHaveValue('Vue')

  await userEvent.keyboard('{ArrowDown}')
  await expect.element(list.row).toBeVisible()
  await expect.element(list.input).toHaveAttribute('aria-activedescendant', list.screen.getByRole('option', { name: 'Vue' }).element().id)
  await userEvent.keyboard('{ArrowDown}')
  await expect.element(list.input).toHaveAttribute('aria-activedescendant', list.row.element().id)
  await userEvent.keyboard('{Enter}')

  expect(list.onLoadMore).toHaveBeenCalledOnce()
  expect(list.onChange.mock.calls).toEqual([['vue']])
  await expect.element(list.row).toBeVisible()
  await expect.element(list.input).toHaveValue('Vue')
})
