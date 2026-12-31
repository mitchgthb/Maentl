import * as React from "react"
import { ChevronDown, X } from "lucide-react"
import { rules } from "@/lib/inputRules"
import { cn } from "@/lib/utils"
import { tr } from "@/lib/i18n"

/** What can be typed to search: one line, as long as the API accepts. */
const searchRule = rules.line(100)

export interface ComboOption {
  value: string
  label: string
  /** Shown before the label and searched too, e.g. the client number. */
  hint?: string
  /** Options with the same group are listed under one heading, in the order given. */
  group?: string
}

export interface ComboboxProps {
  value: string
  onChange: (value: string) => void
  options: ComboOption[]
  placeholder?: string
  /** Shown in the empty field when nothing is chosen ("All clients", "Choose a dossier…"). */
  emptyLabel?: string
  /** Whether the choice can be cleared with the × in the field (default true). */
  clearable?: boolean
  /** What to show for the current value when it is not among the options (a server search left it out). */
  valueLabel?: string | null
  /** Called with what the user types, a moment after they stop, for lists too long to load at once. */
  onSearch?: (query: string) => void
  loading?: boolean
  disabled?: boolean
  id?: string
  className?: string
  "aria-label"?: string
  /** At most this many matches are shown; typing more narrows the list. */
  maxShown?: number
}

/** Lower case, without accents: "Café Ü" matches "cafe u". */
const fold = (text: string) =>
  text
    .normalize("NFD")
    .replace(/\p{M}/gu, "")
    .toLowerCase()

/** Every typed word must appear somewhere: "jansen ib 25" finds "IB-aangifte 2025 — Jansen BV". */
const matches = (option: ComboOption, query: string) => {
  const words = fold(query).split(/\s+/).filter(Boolean)
  if (words.length === 0) return true
  const text = fold(`${option.hint ?? ""} ${option.label} ${option.group ?? ""}`)
  return words.every((w) => text.includes(w))
}

/**
 * A list to pick from by typing (WAI-ARIA combobox): focus or click opens it, typing narrows it,
 * arrows move, Enter picks, Escape closes. For thousands of clients or dossiers instead of a
 * dropdown to scroll through.
 */
export const Combobox: React.FC<ComboboxProps> = ({
  value,
  onChange,
  options,
  placeholder = tr("Type to search…"),
  emptyLabel,
  clearable = true,
  valueLabel,
  onSearch,
  loading,
  disabled,
  id,
  className,
  "aria-label": ariaLabel,
  maxShown = 50,
}) => {
  const listId = React.useId()
  const input = React.useRef<HTMLInputElement>(null)
  const [open, setOpen] = React.useState(false)
  const [query, setQuery] = React.useState("")
  const [active, setActive] = React.useState(0)
  // The label of what was picked, kept for when a later search no longer lists it.
  const [picked, setPicked] = React.useState<ComboOption | null>(null)

  const selectedLabel =
    value === ""
      ? ""
      : (options.find((o) => o.value === value)?.label ?? (picked?.value === value ? picked.label : (valueLabel ?? "")))

  // Tell the owner what to search for once typing pauses.
  React.useEffect(() => {
    if (!onSearch) return
    const timer = window.setTimeout(() => onSearch(query.trim()), 250)
    return () => window.clearTimeout(timer)
  }, [query, onSearch])

  const all = React.useMemo(() => {
    return options.filter((o) => matches(o, query))
  }, [options, query])
  const shown = all.slice(0, maxShown)

  const optionId = (i: number) => `${listId}-${i}`
  React.useEffect(() => {
    if (open) document.getElementById(optionId(active))?.scrollIntoView({ block: "nearest" })
    // eslint-disable-next-line react-hooks/exhaustive-deps -- the id only depends on the index
  }, [active, open])

  const show = () => {
    if (disabled || open) return
    setQuery("")
    setActive(Math.max(0, all.findIndex((o) => o.value === value)))
    setOpen(true)
  }
  const close = () => {
    setOpen(false)
    setQuery("")
  }
  const pick = (option: ComboOption) => {
    setPicked(option)
    onChange(option.value)
    close()
  }

  const onKeyDown = (e: React.KeyboardEvent<HTMLInputElement>) => {
    switch (e.key) {
      case "ArrowDown":
        e.preventDefault()
        if (!open) show()
        else setActive((i) => Math.min(i + 1, shown.length - 1))
        break
      case "ArrowUp":
        e.preventDefault()
        setActive((i) => Math.max(i - 1, 0))
        break
      case "Enter":
        if (open) {
          e.preventDefault() // do not submit the form
          if (shown[active]) pick(shown[active])
        }
        break
      case "Escape":
        if (open) {
          e.preventDefault()
          close()
        }
        break
    }
  }

  return (
    <div className={cn("relative w-full", className)}>
      <input
        ref={input}
        id={id}
        type="text"
        role="combobox"
        aria-label={ariaLabel}
        aria-expanded={open}
        aria-controls={listId}
        aria-autocomplete="list"
        aria-activedescendant={open && shown[active] ? optionId(active) : undefined}
        autoComplete="off"
        spellCheck={false}
        maxLength={searchRule.maxLength}
        disabled={disabled}
        placeholder={open ? selectedLabel || placeholder : (emptyLabel ?? placeholder)} // while typing, the current choice stays visible
        value={open ? query : selectedLabel}
        onFocus={show}
        onClick={show}
        onBlur={close}
        onChange={(e) => {
          if (!open) setOpen(true)
          setQuery(searchRule.clean(e.target.value))
          setActive(0)
        }}
        onKeyDown={onKeyDown}
        className={cn(
          "flex h-10 w-full rounded-md border border-input bg-background py-2 pl-3 pr-8 text-sm",
          "focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring disabled:opacity-50",
        )}
      />
      {clearable && value !== "" && !disabled ? (
        <button
          type="button"
          aria-label={tr("Clear selection")}
          title={tr("Clear selection")}
          className="absolute right-1.5 top-2 rounded p-1 text-muted-foreground hover:bg-secondary hover:text-secondary-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
          onMouseDown={(e) => e.preventDefault()}
          onClick={(e) => {
            e.preventDefault() // inside the field's <label>: do not also open the list
            setPicked(null)
            onChange("")
            close()
          }}
        >
          <X className="size-4" />
        </button>
      ) : (
        <ChevronDown className="pointer-events-none absolute right-2 top-3 size-4 text-muted-foreground" aria-hidden />
      )}
      {open && (
        <ul
          id={listId}
          role="listbox"
          aria-label={ariaLabel}
          className="absolute z-50 mt-1 max-h-72 w-full overflow-auto rounded-md border bg-popover py-1 text-sm text-popover-foreground shadow-lg"
          // Keep focus in the input while clicking in the list, and keep clicks on headings from reaching the label.
          onMouseDown={(e) => e.preventDefault()}
          onClick={(e) => e.preventDefault()}
        >
          {shown.map((option, i) => {
            const heading = option.group !== undefined && option.group !== shown[i - 1]?.group ? option.group : null
            return (
              <React.Fragment key={`${option.value}-${i}`}>
                {heading && (
                  <li role="presentation" className="px-3 pb-1 pt-2 text-xs font-medium text-muted-foreground">
                    {heading}
                  </li>
                )}
                <li
                  id={optionId(i)}
                  role="option"
                  aria-selected={option.value === value}
                  className={cn(
                    "cursor-pointer px-3 py-1.5",
                    i === active && "bg-secondary text-secondary-foreground",
                    option.value === value && "font-medium",
                  )}
                  onMouseEnter={() => setActive(i)}
                  onClick={(e) => {
                    // The field around the picker is a <label>: without this its click would reach the input and reopen the list.
                    e.preventDefault()
                    pick(option)
                  }}
                >
                  {option.hint && <span className="mr-2 font-mono text-muted-foreground">{option.hint}</span>}
                  {option.label}
                </li>
              </React.Fragment>
            )
          })}
          {shown.length === 0 && (
            <li role="presentation" className="px-3 py-2 text-muted-foreground">
              {loading ? tr("Searching…") : tr("Nothing found")}
            </li>
          )}
          {all.length > shown.length && (
            <li role="presentation" className="border-t px-3 pt-2 text-xs text-muted-foreground">
              {tr("{0} of {1} shown, type more to narrow it down", shown.length, all.length)}
            </li>
          )}
          {loading && shown.length > 0 && (
            <li role="presentation" className="px-3 pt-1 text-xs text-muted-foreground">
              {tr("Searching…")}
            </li>
          )}
        </ul>
      )}
    </div>
  )
}
