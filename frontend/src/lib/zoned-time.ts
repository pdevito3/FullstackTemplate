import {
  type CalendarDate,
  type CalendarDateTime,
  fromAbsolute,
  getLocalTimeZone,
  toCalendarDate,
  toCalendarDateTime,
  toZoned,
} from '@internationalized/date'

/**
 * The IANA time zone of a place, for example `America/Chicago`, as the Server `TimeZoneId` holds it. Make one with
 * `parseTimeZone` from an API field, or take the zone of the browser with `browserTimeZone` on a page with no place.
 */
export type TimeZone = string & { readonly __brand: 'TimeZone' }

/**
 * Reads the zone of a place from an API field. It corrects the case, so `america/chicago` gives `America/Chicago`, but
 * it keeps a new name such as `Asia/Kolkata`, which the browser knows as `Asia/Calcutta`. An ID in
 * `PLACE_OF_SYSTEM_V_ID` gives the zone of its place, so `EST5EDT` gives `America/New_York`.
 * Throws a `RangeError` for a zone that the browser does not know.
 */
export function parseTimeZone(value: string): TimeZone {
  const zone = PLACE_OF_SYSTEM_V_ID.get(value.toUpperCase()) ?? value
  const resolved = new Intl.DateTimeFormat('en-US', { timeZone: zone }).resolvedOptions().timeZone

  // SAFETY: Intl.DateTimeFormat threw a RangeError above for a zone that the browser does not know, so the browser knows
  // both the zone and the name that it resolved the zone to.
  return (resolved.toLowerCase() === zone.toLowerCase() ? resolved : zone) as TimeZone
}

/**
 * tzdata gives these System V IDs the US rules. From 1967 on, those rules are the rules of New York, Chicago, Denver,
 * and Los Angeles. In some builds of tzdata 2024b and later, the IDs are links to these places. In others, such as
 * those of macOS and Ubuntu 24.04, they are separate zones that differ from the place before 1967. The Server accepts
 * the IDs, but WebKit 27.2 throws a `RangeError` for them, and Chromium names them by a bare offset, for example
 * "GMT-05:00". So a time before 1967 can show with another offset than the Server gives.
 */
const PLACE_OF_SYSTEM_V_ID = new Map([
  ['EST5EDT', 'America/New_York'],
  ['CST6CDT', 'America/Chicago'],
  ['MST7MDT', 'America/Denver'],
  ['PST8PDT', 'America/Los_Angeles'],
])

/** The zone of the browser. Use it only for a time that belongs to the user, not to a place. */
export function browserTimeZone(): TimeZone {
  // SAFETY: getLocalTimeZone gives the timeZone of Intl.DateTimeFormat().resolvedOptions(), so the browser knows it. No
  // code calls setLocalTimeZone, which could put another string there.
  return getLocalTimeZone() as TimeZone
}

/**
 * The name of the zone that a user knows, from the time zone names of the browser: the place, for example "Germany Time",
 * or the name that people at the place use, for example "Eastern Time". It shows a bare offset only when the browser
 * has no name for the zone. The name is in English, as the text of the SPA is.
 */
export function timeZoneLabel(zone: TimeZone): string {
  const names = (['shortGeneric', 'longGeneric', 'long'] as const).map(
    (timeZoneName) =>
      new Intl.DateTimeFormat('en-US', { timeZone: zone, timeZoneName })
        .formatToParts()
        .find((part) => part.type === 'timeZoneName')?.value ?? '',
  )

  const name = names.find(isWordName) ?? names[names.length - 1]

  return CLEAR_NAME_OF_ZONE.get(name) ?? name
}

/**
 * Chromium makes these names from the old ID of a zone that IANA renamed, for `America/Nuuk` too. They name a place by
 * a name that it no longer has, or another place: Enderbury is not Kanton. WebKit and Node give the current names.
 * These are the only such names in a scan of 597 zones. Other Chromium names come from a current ID, as "Sao Paulo Time".
 * "DumontDUrville Time" is the exact tail of its ID, which rule 1 of docs/messages.md refuses.
 */
const CLEAR_NAME_OF_ZONE = new Map([
  ['Godthab Time', 'Nuuk Time'],
  ['Truk Time', 'Chuuk Time'],
  ['Ponape Time', 'Pohnpei Time'],
  ['Enderbury Time', 'Canton Island Time'],
  ['DumontDUrville Time', "Dumont d'Urville Time"],
])

/**
 * The message for a typed time that the clocks skip in a spring gap, as `instantAt` gives null for it. With no zone, the
 * time is in the zone of the browser, so the message names no zone. docs/messages.md rule 4: one rule, one message.
 */
export function springGapMessage(zone?: TimeZone): string {
  return `This time does not exist${zone ? ` in ${timeZoneLabel(zone)}` : ''} on that day, because the clocks go forward. Choose another time.`
}

/** Not an abbreviation, such as "ET" or "PT (Canada)", and not an offset, such as "GMT-5". */
function isWordName(name: string): boolean {
  return name.includes(' ') && !/^[A-Z]+ /.test(name)
}

/** Today at the place, as `ZonedDate.TodayAt` on the Server. */
export function todayAt(zone: TimeZone, now: Date): CalendarDate {
  return toCalendarDate(fromAbsolute(now.getTime(), zone))
}

export function wallClockAt(instant: Date, zone: TimeZone): CalendarDateTime {
  return toCalendarDateTime(fromAbsolute(instant.getTime(), zone))
}

/**
 * The instant of a wall clock time at the place, as `TimeZoneId.ToInstant` on the Server. A time in the spring gap
 * does not exist, so it gives null. A time in the repeated fall hour gives the first of the two instants.
 */
export function instantAt(wallClock: CalendarDateTime, zone: TimeZone): Date | null {
  const zoned = toZoned(wallClock, zone, 'earlier')

  return toCalendarDateTime(zoned).compare(wallClock) === 0 ? zoned.toDate() : null
}

/** The first instant of a date at the place, as `ZonedDate.Start`: local midnight, or the end of a gap at midnight. */
export function startOfDayAt(date: CalendarDate, zone: TimeZone): Date {
  return toZoned(date, zone, 'compatible').toDate()
}

/** The offset of the place from UTC at the instant, as ISO 8601 writes it, for example `-05:00`. */
export function offsetAt(instant: Date, zone: TimeZone): string {
  const minutes = fromAbsolute(instant.getTime(), zone).offset / 60_000
  const sign = minutes < 0 ? '-' : '+'
  const hours = String(Math.trunc(Math.abs(minutes) / 60)).padStart(2, '0')

  return `${sign}${hours}:${String(Math.abs(minutes) % 60).padStart(2, '0')}`
}

/** True when the wall clock of the place shows the time of the instant twice, as on the night that the clocks go back. */
export function isRepeatedAt(instant: Date, zone: TimeZone): boolean {
  const wallClock = wallClockAt(instant, zone)

  return toZoned(wallClock, zone, 'earlier').compare(toZoned(wallClock, zone, 'later')) !== 0
}

/**
 * Formats a date that has no time, such as a `DateOnly` from the Server. It shows the same day in each zone of the
 * browser. `new Date('2026-03-14')` is midnight UTC, which is March 13 in the browser west of UTC.
 */
export function formatDate(date: CalendarDate, options: Intl.DateTimeFormatOptions, locale?: string): string {
  return new Intl.DateTimeFormat(locale, { ...options, timeZone: 'UTC' }).format(date.toDate('UTC'))
}

/** Formats a wall clock time with no zone, such as a Server `DateTime` in a `timestamp without time zone` column. */
export function formatWallClock(wallClock: CalendarDateTime, options: Intl.DateTimeFormatOptions, locale?: string): string {
  return new Intl.DateTimeFormat(locale, { ...options, timeZone: 'UTC' }).format(wallClock.toDate('UTC'))
}

interface FormatInstantOptions
  extends Omit<Intl.DateTimeFormatOptions, 'timeZone' | 'timeZoneName' | 'dateStyle' | 'timeStyle'> {
  /** Name the zone, for a user who can be in another zone than the place. */
  showZone?: boolean
}

function timeZoneNameFor(isRepeatedTime: boolean, showZone: boolean) {
  if (isRepeatedTime) return 'shortOffset'

  return showZone ? 'short' : undefined
}

/**
 * Formats an instant in the zone of its place. A time in the repeated fall hour shows its offset, for example
 * `1:30 AM GMT-5`, because the place shows the same wall clock time twice.
 */
export function formatInstant(
  instant: Date,
  zone: TimeZone,
  { showZone = false, ...options }: FormatInstantOptions,
  locale?: string,
): string {
  const isRepeatedTime = options.hour !== undefined && isRepeatedAt(instant, zone)
  const timeZoneName = timeZoneNameFor(isRepeatedTime, showZone)

  return new Intl.DateTimeFormat(locale, { ...options, timeZone: zone, timeZoneName }).format(instant)
}
