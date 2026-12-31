// The texts of the popup and the button in Dutch, by the English text in the code. {0}, {1}, … are filled in.
// The language is the browser's own. test/texts.test.ts checks that every text is here.

export const nl: Record<string, string> = {
  // Pairing
  "Pair": "Koppelen",
  "Pair this browser with Midiora": "Deze browser koppelen met Midiora",
  "In Midiora, open Devices and click Pair a device. Type the address and the code shown there.": "Open in Midiora Mijn apparaten en klik op Apparaat koppelen. Typ het adres en de code die je daar ziet.",
  "Midiora address": "Adres van Midiora",
  "Pairing code": "Koppelcode",
  "https://midiora.yourfirm.nl": "https://midiora.jouwkantoor.nl",
  "Check the address.": "Controleer het adres.",
  "Without this permission the extension cannot send to Midiora.": "Zonder deze toestemming kan de extensie niets naar Midiora sturen.",
  "Pairing failed.": "Koppelen mislukt.",

  // What it is doing
  "Paused in Midiora, for all your devices. Resume it there under My data.": "Gepauzeerd in Midiora, voor al je apparaten. Hervat het daar onder Mijn gegevens.",
  "Paused until you resume.": "Gepauzeerd tot je hervat.",
  "Paused in Midiora, for all your devices, until {0}.": "Gepauzeerd in Midiora, voor al je apparaten, tot {0}.",
  "Paused until {0}.": "Gepauzeerd tot {0}.",
  "Midiora cannot be reached. Activity is kept and sent later.": "Midiora is niet bereikbaar. Activiteit wordt bewaard en later verstuurd.",
  "Recording the firm's business sites while you work in this browser.": "Legt de zakelijke sites van je kantoor vast terwijl je in deze browser werkt.",
  "Resume": "Hervatten",
  "Send now": "Nu versturen",
  "Unpair this browser": "Deze browser ontkoppelen",
  "Unpair this browser? Activity not yet sent is deleted.": "Deze browser ontkoppelen? Wat nog niet verstuurd is wordt verwijderd.",
  "Open Midiora": "Midiora openen",
  "sent": "verstuurd",
  "Remove": "Verwijderen",
  "Delete this block before it is sent": "Verwijder dit blok voordat het wordt verstuurd",
  "{0} · {1} min": "{0} · {1} min",
  "(no title)": "(geen titel)",
  "Show the whole day in Midiora": "Bekijk de hele dag in Midiora",
  "Nothing recorded today yet.": "Vandaag nog niets vastgelegd.",
  "Business sites ({0})": "Zakelijke sites ({0})",
  "These sites are recorded with page title and address. Every other site only as \"Other browsing\", without address. Private windows are never recorded. Your firm admin sets this list in Midiora.":
    "Van deze sites worden de titel en het adres van de pagina vastgelegd. Van elke andere site alleen \"Other browsing\" (overig browsen), zonder adres. Privévensters worden nooit vastgelegd. De beheerder van je kantoor stelt deze lijst in Midiora in.",
  "None.": "Geen.",
  "Signed in as {0}": "Ingelogd als {0}",
  "Pause 15 min": "Pauze 15 min",
  "Pause 1 hour": "Pauze 1 uur",
  "Until I resume": "Tot ik hervat",
  "Today": "Vandaag",
  "The extension could not start. Reload it from the extensions page.": "De extensie kon niet starten. Laad haar opnieuw via de pagina met extensies.",

  // The button in the toolbar
  "Midiora: not paired": "Midiora: niet gekoppeld",
  "Midiora: recording business sites for {0}": "Midiora: legt zakelijke sites vast voor {0}",
  "Midiora: paused": "Midiora: gepauzeerd",
  "Midiora: offline, activity is kept until Midiora can be reached": "Midiora: offline, activiteit wordt bewaard tot Midiora bereikbaar is",
}

/** Messages from the rest of the extension and from the server: made in English, put in Dutch when they are shown. */
export const nlMessages: Record<string, string> = {
  "Enter the Midiora address, for example https://midiora.yourfirm.nl.": "Vul het adres van Midiora in, bijvoorbeeld https://midiora.jouwkantoor.nl.",
  "The address must start with https://.": "Het adres moet met https:// beginnen.",
  "The address cannot contain a user name or password.": "Er mag geen gebruikersnaam of wachtwoord in het adres staan.",
  "Enter the whole address, without *.": "Vul het hele adres in, zonder *.",
  "The answer did not come from Midiora.": "Het antwoord kwam niet van Midiora.",
  "The pairing code is not valid or has expired.": "De koppelcode klopt niet of is verlopen.",
  "The pairing code is not valid or has expired. Create a new one in Midiora.": "De koppelcode klopt niet of is verlopen. Maak een nieuwe in Midiora.",
  "Midiora answered {0}. Try again later.": "Midiora antwoordde {0}. Probeer het later opnieuw.",
  "Midiora answered {0}.": "Midiora antwoordde {0}.",
  "Too much at once.": "Te veel in één keer.",
  "This browser is no longer paired with Midiora. Pair it again.": "Deze browser is niet meer gekoppeld met Midiora. Koppel opnieuw.",
  "This browser is no longer paired with Midiora.": "Deze browser is niet meer gekoppeld met Midiora.",
  "Midiora cannot be reached.": "Midiora is niet bereikbaar.",
  "Allow the extension to reach this Midiora address, then try again.": "Geef de extensie toestemming voor dit adres van Midiora, en probeer het opnieuw.",
  "Without this permission the extension cannot send to Midiora.": "Zonder deze toestemming kan de extensie niets naar Midiora sturen.",
  "Pairing failed.": "Koppelen mislukt.",
  "Something went wrong.": "Er ging iets mis.",
}

export const language: "en" | "nl" = typeof navigator !== "undefined" && navigator.language?.toLowerCase().startsWith("nl") ? "nl" : "en"

const find = (list: Record<string, string>, text: string): string => (Object.hasOwn(list, text) ? list[text] : text)

/** The text in the language of the browser. */
export const tr = (text: string, ...values: (string | number)[]): string =>
  (language === "nl" ? find(nl, text) : text).replace(/\{(\d)\}/g, (_, i: string) => String(values[Number(i)] ?? ""))

export const inDutch = (message: string): string => {
  const answered = /^Midiora answered (\d{3})\./.exec(message)
  return answered ? find(nlMessages, message.replace(answered[1], "{0}")).replace("{0}", answered[1]) : find(nlMessages, message)
}

/** A message in the language of the browser; one that is not in the list stays as it is. */
export const shownMessage = (message: string): string => (language === "nl" ? inDutch(message) : message)
