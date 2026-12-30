import type { ChangeEvent } from "react"

/**
 * "Security at the door" in the browser: each field takes only the characters its value can have,
 * up to its length, while the user types or pastes. The server checks the same rules again (it is
 * the real door); this only makes a wrong value hard to enter and easy to see.
 */
export interface InputRule {
  /** Turns what was typed or pasted into what the field may hold. */
  clean: (text: string) => string
  maxLength?: number
  inputMode?: "text" | "numeric" | "decimal" | "email"
}

/** Control characters and invisible characters (zero-width, text-direction marks) are never part of a value. */
const isHidden = (code: number) =>
  (code >= 0x200b && code <= 0x200f) || (code >= 0x202a && code <= 0x202e) || (code >= 0x2060 && code <= 0x2069) || code === 0xfeff

const keep = (text: string, allow: (ch: string, code: number) => boolean) =>
  Array.from(text)
    .filter((ch) => allow(ch, ch.codePointAt(0)!))
    .join("")

const isControl = (code: number) => code < 32 || code === 127
const isDigit = (ch: string) => ch >= "0" && ch <= "9"

const digits = (max: number): InputRule => ({
  clean: (t) => keep(t, isDigit).slice(0, max),
  maxLength: max,
  inputMode: "numeric",
})

export const rules = {
  /** One line of text: names, descriptions, search. */
  line: (max: number): InputRule => ({ clean: (t) => keep(t, (_, c) => !isControl(c) && !isHidden(c)).slice(0, max), maxLength: max }),

  /** Several lines: notes. Line breaks and tabs stay. */
  lines: (max: number): InputRule => ({
    clean: (t) => keep(t, (ch, c) => ch === "\n" || ch === "\t" || (!isControl(c) && !isHidden(c))).slice(0, max),
    maxLength: max,
  }),

  digits,

  /** A tax year: four digits, starting with 1 or 2 (the server takes 2000 to 2100). */
  year: (): InputRule => ({
    clean: (t) => {
      const d = keep(t, isDigit).slice(0, 4)
      return d === "" || d[0] === "1" || d[0] === "2" ? d : ""
    },
    maxLength: 4,
    inputMode: "numeric",
  }),

  /** Money in euros: digits with at most two decimals; a comma becomes a point. */
  money: (maxWhole: number): InputRule => ({
    clean: (t) => {
      const text = keep(t.replace(/,/g, "."), (ch) => isDigit(ch) || ch === ".")
      const [whole, ...rest] = text.split(".")
      return rest.length === 0 ? whole.slice(0, maxWhole) : `${whole.slice(0, maxWhole)}.${rest.join("").slice(0, 2)}`
    },
    maxLength: maxWhole + 3,
    inputMode: "decimal",
  }),

  kvk: (): InputRule => digits(8),

  /** Dutch VAT number, NL123456789B01: capitals and digits only. */
  vat: (): InputRule => ({
    clean: (t) => keep(t.toUpperCase(), (ch) => isDigit(ch) || (ch >= "A" && ch <= "Z")).slice(0, 14),
    maxLength: 14,
  }),

  /** Client number: letters, digits and . _ / - (as in the firm's own administration). */
  clientNumber: (): InputRule => ({
    clean: (t) => keep(t, (ch) => /[A-Za-z0-9._/-]/.test(ch)).slice(0, 50),
    maxLength: 50,
  }),

  /** Domains, separated by commas, spaces or new lines: lower case letters, digits, dots and dashes. */
  domains: (max: number): InputRule => ({
    clean: (t) => keep(t.toLowerCase(), (ch) => /[a-z0-9.\-,; \n]/.test(ch)).slice(0, max),
    maxLength: max,
  }),

  /** Web sites, one per line: domains, or addresses pasted from the browser (the server keeps only the domain). */
  sites: (max: number): InputRule => ({
    clean: (t) => keep(t.toLowerCase(), (ch, c) => c === 10 || /[a-z0-9.,;:/* -]/.test(ch)).slice(0, max),
    maxLength: max,
  }),

  /** Programs, one per line or separated by commas; a whole path may be pasted (the server keeps only the name). */
  apps: (max: number): InputRule => ({
    clean: (t) => keep(t, (ch, c) => c === 10 || (!isControl(c) && !isHidden(c) && !'*?"<>|'.includes(ch))).slice(0, max),
    maxLength: max,
  }),

  /** Folder names, separated by commas: no characters a Windows folder name cannot have. */
  folders: (max: number): InputRule => ({
    clean: (t) => keep(t, (ch, c) => !isControl(c) && !isHidden(c) && !'\\/:*?"<>|'.includes(ch)).slice(0, max),
    maxLength: max,
  }),

  email: (): InputRule => ({
    clean: (t) => keep(t, (ch, c) => !isControl(c) && !isHidden(c) && ch !== " ").slice(0, 256),
    maxLength: 256,
    inputMode: "email",
  }),

  /** An id as Microsoft shows it: 36 characters, 0-9, a-f and dashes. */
  id: (): InputRule => ({ clean: (t) => keep(t.toLowerCase(), (ch) => /[0-9a-f-]/.test(ch)).slice(0, 36), maxLength: 36 }),

  /** A password: anything a person can type, up to what the server will look at. */
  password: (): InputRule => ({ clean: (t) => t.slice(0, 512), maxLength: 512 }),

  /** A one-time or recovery code: letters, digits, spaces and dashes. */
  code: (max: number): InputRule => ({
    clean: (t) => keep(t, (ch) => /[A-Za-z0-9 -]/.test(ch)).slice(0, max),
    maxLength: max,
  }),
} satisfies Record<string, (...args: never[]) => InputRule>

/**
 * Props for an input: the rule's length and keyboard, and an onChange that cleans the text before
 * the form sees it. Works with react-hook-form's register() and with plain value/onChange.
 */
export function constrain<P extends { onChange?: (e: ChangeEvent<HTMLInputElement | HTMLTextAreaElement>) => unknown }>(
  props: P,
  rule: InputRule,
) {
  return {
    ...props,
    maxLength: rule.maxLength,
    inputMode: rule.inputMode,
    spellCheck: rule.inputMode === "numeric" || rule.inputMode === "decimal" ? false : undefined,
    onChange: (e: ChangeEvent<HTMLInputElement | HTMLTextAreaElement>) => {
      const cleaned = rule.clean(e.target.value)
      if (cleaned !== e.target.value) e.target.value = cleaned
      return props.onChange?.(e)
    },
  }
}
