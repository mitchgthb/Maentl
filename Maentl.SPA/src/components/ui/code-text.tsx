import type React from "react"
import { cn } from "@/lib/utils"

/**
 * Shows a secret or code so every character can be read back without doubt: a monospace font with
 * a slashed zero, digits in a different colour and underlined, and groups of four.
 * The text itself is unchanged for copying (spaces are only visual).
 */
export const CodeText: React.FC<{ value: string; group?: number; className?: string }> = ({
  value,
  group = 4,
  className,
}) => (
  <code
    className={cn("font-mono text-base tracking-wider", className)}
    style={{ fontVariantNumeric: "slashed-zero", fontFeatureSettings: '"zero" 1' }}
    aria-label={value.split("").join(" ")}
  >
    {value.split("").map((ch, i) => (
      <span key={i} className={cn(i > 0 && i % group === 0 && "ml-2")}>
        {/[0-9]/.test(ch) ? <span className="font-semibold text-blue-700 underline decoration-dotted">{ch}</span> : ch}
      </span>
    ))}
  </code>
)
