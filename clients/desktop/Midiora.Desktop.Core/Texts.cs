using System.Globalization;

namespace Midiora.Desktop.Core
{
    /// <summary>
    /// The texts of the tray app in Dutch, by the English text in the code. {0}, {1}, … are filled in.
    /// The log stays English. A test checks that every text in the windows and the menu is here.
    /// </summary>
    public static class Texts
    {
        /// <summary>English until the app starts and asks Windows, so the tests give the same everywhere.</summary>
        public static bool Dutch { get; set; }

        public static void FollowWindows() => Dutch = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "nl";

        /// <summary>The text in the language of Windows. One that is not in the list, such as a new message of the server, stays as it is.</summary>
        public static string Tr(string text) => Dutch ? Nl.GetValueOrDefault(text, text) : text;

        public static string Tr(string text, params object?[] values) => string.Format(CultureInfo.InvariantCulture, Tr(text), values);

        public static IReadOnlyDictionary<string, string> Nl { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // The menu
            ["Pause"] = "Pauzeren",
            ["15 minutes"] = "15 minuten",
            ["1 hour"] = "1 uur",
            ["Until I resume"] = "Tot ik hervat",
            ["Resume tracking"] = "Vastleggen hervatten",
            ["Don't record a window"] = "Een venster niet vastleggen",
            ["No windows yet"] = "Nog geen vensters",
            ["Ticked: not recorded until you close it"] = "Aangevinkt: niet vastgelegd tot je het sluit",
            ["See my data…"] = "Mijn gegevens bekijken…",
            ["Open Midiora"] = "Midiora openen",
            ["Pair this computer…"] = "Deze computer koppelen…",
            ["Unpair this computer…"] = "Deze computer ontkoppelen…",
            ["Start with Windows"] = "Starten met Windows",
            ["Start with Windows…"] = "Starten met Windows…",
            ["Exit"] = "Afsluiten",

            // What it is doing. Short: with "Midiora · " in front it must fit in 63 characters.
            ["Midiora: not paired"] = "Midiora: niet gekoppeld",
            ["Pair this computer to start"] = "Koppel deze computer om te beginnen",
            ["Paused"] = "Gepauzeerd",
            ["Paused until {0}"] = "Gepauzeerd tot {0}",
            ["Paused in Midiora (My data)"] = "Gepauzeerd in Midiora (Mijn gegevens)",
            ["Paused in Midiora (My data) until {0}"] = "Gepauzeerd in Midiora (Mijn gegevens) tot {0}",
            ["Offline · {0} waiting"] = "Offline · {0} wachten",
            ["Tracking · {0} waiting"] = "Legt vast · {0} wachten",
            ["Tracking · sent {0} · {1} waiting"] = "Legt vast · verstuurd {0} · {1} wachten",
            [" · 1 window not recorded"] = " · 1 venster niet vastgelegd",
            [" · {0} windows not recorded"] = " · {0} vensters niet vastgelegd",

            // Messages
            ["This app no longer records that browser window. The Midiora browser extension still does. To stop both, open a private (incognito) window and tick that one here."] =
                "Deze app legt dat browservenster niet meer vast. De browserextensie van Midiora nog wel. Open een privévenster (incognito) en vink dat hier aan om beide te stoppen.",
            ["Paired as {0}. Tracking has started."] = "Gekoppeld als {0}. Het vastleggen is begonnen.",
            ["Unpair this computer? Midiora stops tracking and removes everything it kept on this computer, including activity not sent yet."] =
                "Deze computer ontkoppelen? Midiora stopt met vastleggen en verwijdert alles wat het op deze computer bewaarde, ook wat nog niet verstuurd is.",
            ["This computer was disconnected from Midiora by your firm. Unsent activity was removed. Pair it again to continue."] =
                "Je kantoor heeft deze computer losgekoppeld van Midiora. Wat nog niet verstuurd was is verwijderd. Koppel opnieuw om verder te gaan.",

            // Pairing
            ["Pair"] = "Koppelen",
            ["Cancel"] = "Annuleren",
            ["Pair this computer with Midiora"] = "Deze computer koppelen met Midiora",
            ["In Midiora, open Devices → Pair a device, and type the code it shows.\nThe code has no 0, O, 1 or I. It works once, for 10 minutes."] =
                "Open in Midiora Mijn apparaten → Apparaat koppelen, en typ de code die je daar ziet.\nIn de code zit geen 0, O, 1 of I. Hij werkt één keer, 10 minuten lang.",
            ["Pairing code"] = "Koppelcode",
            ["This computer"] = "Deze computer",
            ["Midiora address"] = "Adres van Midiora",
            ["Fill in the pairing code and a name for this computer."] = "Vul de koppelcode en een naam voor deze computer in.",
            ["Cannot reach Midiora at {0}. Check the address and your connection."] = "Midiora is niet bereikbaar op {0}. Controleer het adres en je verbinding.",
            ["Use the https:// address of your Midiora server."] = "Gebruik het https://-adres van je Midiora-server.",
            ["The answer did not come from Midiora."] = "Het antwoord kwam niet van Midiora.",
            ["The server answered {0}."] = "De server antwoordde {0}.",
            // … and what the server can say to it
            ["The pairing code is not valid or has expired. Create a new one in Midiora."] = "De koppelcode klopt niet of is verlopen. Maak een nieuwe in Midiora.",
            ["Too many tries from your network. Wait a minute and try again."] = "Te veel pogingen vanaf je netwerk. Wacht een minuut en probeer het opnieuw.",
            ["Midiora is too busy at the moment. Try again in a minute."] = "Midiora heeft het nu te druk. Probeer het over een minuut opnieuw.",

            // My data
            ["Midiora: my data today"] = "Midiora: mijn gegevens van vandaag",
            ["Midiora records the app and window in front of you (for a browser only the app and the time, or a PDF file from this computer or the network), the document path, {0}. It never records keystrokes, screenshots or document text. Only you see this list; your time entries are made from it after you confirm them."] =
                "Midiora legt het programma en venster vast waar je in werkt (bij een browser alleen het programma en de tijd, of een PDF-bestand van deze computer of het netwerk), waar het document staat, {0}. Het legt nooit toetsaanslagen, schermafbeeldingen of tekst uit documenten vast. Alleen jij ziet deze lijst; na jouw bevestiging worden er uren van gemaakt.",
            ["and identifiers it finds in the first pages of open documents (client number, KvK, VAT number, e-mail domain)"] =
                "en kenmerken op de eerste pagina's van open documenten (klantnummer, KvK, btw-nummer, maildomein)",
            ["and identifiers in those names (client number, KvK, VAT number, e-mail domain); it does not open your documents"] =
                "en kenmerken in die namen (klantnummer, KvK, btw-nummer, maildomein); het opent je documenten niet",
            ["Your firm never records: {0}."] = "Je kantoor legt nooit vast: {0}.",
            ["Time"] = "Tijd",
            ["Length"] = "Duur",
            ["App"] = "Programma",
            ["Window"] = "Venster",
            ["Document"] = "Document",
            ["Found"] = "Gevonden",
            ["Status"] = "Status",
            ["sent"] = "verstuurd",
            ["waiting"] = "wacht",
            ["(browser or private window: title not recorded)"] = "(browser of privévenster: titel niet vastgelegd)",
            ["Remove selected (not sent yet)"] = "Selectie verwijderen (nog niet verstuurd)",
            ["Refresh"] = "Vernieuwen",
            ["Close"] = "Sluiten",
        };
    }
}
