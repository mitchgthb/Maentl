import type React from "react"
import LanguageSelect from "@/components/LanguageSelect"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"

/** The pages before the app itself: signing in, accepting an invitation, connecting an authenticator app. */
const WelcomePage: React.FC<{ title: string; description: React.ReactNode; children: React.ReactNode }> = ({ title, description, children }) => (
  <div className="bg-brand flex min-h-screen flex-col items-center justify-center gap-8 p-4">
    <img src="/midiora-logo-white.svg" alt="Midiora" width="1700" height="835" className="h-28 w-auto" />
    <Card className="w-full max-w-md shadow-xl">
      <CardHeader className="text-center">
        <CardTitle role="heading" aria-level={1}>
          {title}
        </CardTitle>
        <CardDescription>{description}</CardDescription>
      </CardHeader>
      <CardContent className="space-y-4">{children}</CardContent>
    </Card>
    <LanguageSelect className="text-blue-100" />
  </div>
)

export default WelcomePage
