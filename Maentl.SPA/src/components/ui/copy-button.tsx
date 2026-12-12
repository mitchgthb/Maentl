import type React from "react"
import { useState } from "react"
import { Check, Copy } from "lucide-react"
import { Button } from "@/components/ui/button"

export const CopyButton: React.FC<{ text: string; label?: string; size?: "sm"; className?: string }> = ({
  text,
  label = "Copy",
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
      {state === "copied" ? <Check /> : <Copy />}
      <span aria-live="polite">{state === "copied" ? "Copied" : state === "failed" ? "Select and copy by hand" : label}</span>
    </Button>
  )
}
