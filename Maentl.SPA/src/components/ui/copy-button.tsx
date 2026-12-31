import type React from "react"
import { useState } from "react"
import { Check } from "lucide-react"
import { CopyIcon } from "@/components/icons"
import { Button } from "@/components/ui/button"
import { tr } from "@/lib/i18n"

export const CopyButton: React.FC<{ text: string; label?: string; size?: "sm"; className?: string }> = ({
  text,
  label = tr("Copy"),
  size,
  className,
}) => {
  const [state, setState] = useState<"idle" | "copied" | "failed">("idle")
  const copy = async () => {
    try {
      await navigator.clipboard.writeText(text)
      setState("copied")
    } catch {
      setState("failed") // the browser refused access to the clipboard
    }
  }
  return (
    <Button type="button" variant="outline" size={size} className={className} onClick={copy}>
      {state === "copied" ? <Check /> : <CopyIcon />}
      <span aria-live="polite">{state === "copied" ? tr("Copied") : state === "failed" ? tr("Select and copy by hand") : label}</span>
    </Button>
  )
}
