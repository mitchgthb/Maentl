import * as React from "react"
import { InSection } from "@/lib/section"
import { cn } from "@/lib/utils"

/** Label, control and the validation message under it. */
export const Field: React.FC<{ label: string; error?: string; className?: string; children: React.ReactNode }> = ({
  label,
  error,
  className,
  children,
}) => (
  <label className={cn("flex flex-col gap-1 text-sm", className)}>
    <span className="font-medium">{label}</span>
    {children}
    {error && <span className="text-xs text-destructive">{error}</span>}
  </label>
)

export const Select = React.forwardRef<HTMLSelectElement, React.ComponentProps<"select">>(
  ({ className, ...props }, ref) => (
    <select
      ref={ref}
      className={cn(
        "flex h-10 w-full rounded-md border border-input bg-background px-3 py-2 text-sm",
        "focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring disabled:opacity-50",
        className,
      )}
      {...props}
    />
  ),
)
Select.displayName = "Select"

export const Textarea = React.forwardRef<HTMLTextAreaElement, React.ComponentProps<"textarea">>(
  ({ className, ...props }, ref) => (
    <textarea
      ref={ref}
      className={cn(
        "flex min-h-20 w-full rounded-md border border-input bg-background px-3 py-2 text-sm",
        "focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring",
        className,
      )}
      {...props}
    />
  ),
)
Textarea.displayName = "Textarea"

const badgeTones = {
  neutral: "bg-gray-200/70 text-gray-700",
  navy: "bg-primary text-primary-foreground",
  blue: "bg-blue-100 text-blue-800",
  green: "bg-green-100 text-green-800",
  amber: "bg-amber-100 text-amber-800",
  red: "bg-red-100 text-red-800",
} as const

export const Badge: React.FC<{ tone?: keyof typeof badgeTones; children: React.ReactNode }> = ({
  tone = "neutral",
  children,
}) => (
  <span className={cn("inline-flex rounded-full px-2 py-0.5 text-xs font-medium", badgeTones[tone])}>{children}</span>
)

/** Page title row with optional actions on the right. */
export const PageHeader: React.FC<{ title: string; description?: string; children?: React.ReactNode }> = ({
  title,
  description,
  children,
}) => {
  // A section has its own title above the tabs.
  const inSection = React.useContext(InSection)
  return (
    <div className="mb-6 flex flex-wrap items-end justify-between gap-4">
      <div>
        {inSection ? <h2 className="text-lg font-semibold">{title}</h2> : <h1 className="text-2xl font-semibold tracking-tight">{title}</h1>}
        {description && <p className="text-sm text-muted-foreground">{description}</p>}
      </div>
      <div className="flex gap-2">{children}</div>
    </div>
  )
}

export const ErrorText: React.FC<{ children?: React.ReactNode }> = ({ children }) =>
  children ? (
    <p role="alert" className="rounded-md border border-destructive/40 bg-destructive/5 px-3 py-2 text-sm text-destructive">
      {children}
    </p>
  ) : null
