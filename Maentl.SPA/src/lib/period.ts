/** Days as the API writes them: yyyy-MM-dd, on the clock of this computer. */

/** Local date as yyyy-MM-dd (what the API's DateOnly expects). */
export const isoDate = (date: Date): string => {
  const pad = (n: number) => String(n).padStart(2, "0")
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`
}

/** A day some days later, or earlier with a negative number. At noon, so a clock change never moves the date. */
export const addDays = (day: string, days: number): string => {
  const date = new Date(`${day}T12:00:00`)
  date.setDate(date.getDate() + days)
  return isoDate(date)
}

/** The first day of this month, or of one some months later or earlier. */
export const monthStart = (months = 0, now = new Date()): string => isoDate(new Date(now.getFullYear(), now.getMonth() + months, 1))

/** The Monday of the week a day is in. */
export const weekStart = (day: string): string => addDays(day, -((new Date(`${day}T12:00:00`).getDay() + 6) % 7))

export interface Period {
  from: string
  to: string
}

/** The periods with a button of their own. What is not over yet ends today: nothing is booked ahead. */
export const periods = (now = new Date()): Record<"thisWeek" | "lastWeek" | "thisMonth" | "lastMonth", Period> => {
  const today = isoDate(now)
  const monday = weekStart(today)
  return {
    thisWeek: { from: monday, to: today },
    lastWeek: { from: addDays(monday, -7), to: addDays(monday, -1) },
    thisMonth: { from: monthStart(0, now), to: today },
    lastMonth: { from: monthStart(-1, now), to: addDays(monthStart(0, now), -1) },
  }
}
