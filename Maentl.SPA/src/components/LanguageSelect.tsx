import type React from "react"
import { LanguageIcon } from "@/components/icons"
import { chooseLanguage, language, type Language } from "@/lib/i18n"
import { cn } from "@/lib/utils"

/** Each language in its own words, so it can be found by who reads only that one. */
const LanguageSelect: React.FC<{ className?: string }> = ({ className }) => (
  <label className={cn("flex items-center gap-1 text-sm", className)}>
    <LanguageIcon aria-hidden className="h-4 w-4" />
    <span className="sr-only">Language / Taal</span>
    <select
      value={language}
      onChange={(e) => chooseLanguage(e.target.value as Language)}
      className="cursor-pointer rounded bg-transparent py-1 focus-visible:outline-2 focus-visible:outline-ring [&>option]:text-foreground"
    >
      <option value="nl" lang="nl">
        Nederlands
      </option>
      <option value="en" lang="en">
        English
      </option>
    </select>
  </label>
)

export default LanguageSelect
