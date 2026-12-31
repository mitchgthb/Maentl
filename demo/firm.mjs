// The made-up firm of the demo. None of these people, companies or numbers exist (.example is never a real site).
// Change what you like: "demo.ps1 reset" only plays the week again; for other people, clients or services: remove, then start.

export const people = [
  // Eva is made by the first step (demo.sh); the others are invited, as in a real firm.
  { id: "eva", name: "Eva Zonnedauw", roles: ["Partner", "Admin"], show: "partner and firm admin" },
  { id: "mark", name: "Mark Dijkhof", roles: ["Manager"], show: "leads the team, approves its time" },
  { id: "lisa", name: "Lisa Bosveld", roles: ["Consultant"], show: "START HERE: yesterday is open in the inbox" },
  { id: "tom", name: "Tom Hendrikse", roles: ["Consultant"], show: "one entry came back with a note" },
  { id: "sanne", name: "Sanne Kuipers", roles: ["Assistant"], show: "manages clients and dossiers" },
]
export const team = { name: "Team MKB", lead: "mark", members: ["lisa", "tom", "sanne"] }

export const services = {
  jr: { name: "Jaarrekening", standardMinutes: 600, chargeBasis: "Hourly", hourlyRate: 125 },
  ib: { name: "IB-aangifte", standardMinutes: 120, chargeBasis: "Standard", hourlyRate: 125, fixedFee: 275, feeOncePerDossier: true },
  vpb: { name: "Vpb-aangifte", standardMinutes: 240, chargeBasis: "Standard", hourlyRate: 125, fixedFee: 650, feeOncePerDossier: true },
  btw: { name: "Btw-aangifte (kwartaal)", standardMinutes: 60, chargeBasis: "StandardPlusExtra", hourlyRate: 125, fixedFee: 150 },
  advies: { name: "Advies", standardMinutes: 60, chargeBasis: "Hourly", hourlyRate: 150 },
  opleiding: { name: "Opleiding", standardMinutes: 60, isInternal: true },
  overleg: { name: "Intern overleg", standardMinutes: 30, isInternal: true },
  kantoor: { name: "Kantoorwerk", standardMinutes: 30, isInternal: true },
}

const company = (number, name, domain, contact, ...work) => ({ number, name, domain, contact, work, kvk: `0000${number}` })
export const clients = [
  company("1041", "Bakkerij Korenaar BV", "bakkerijkorenaar.example", "Joris Korenaar", "jr", "btw"),
  company("1048", "Loodgietersbedrijf Waterpas VOF", "waterpasloodgieters.example", "Ria Waterpas", "btw", "jr"),
  company("1053", "Hoveniersbedrijf Groenrand", "groenrandtuinen.example", "Bas Groenrand", "jr", "btw"),
  company("1057", "Rijwielhuis Tandem BV", "rijwielhuistandem.example", "Nadia Tandem", "advies", "vpb"),
  { number: "1062", name: "Familie Appelhof", contact: "Karin Appelhof", work: ["ib"] },
  { number: "1066", name: "Mevrouw Lindeboog", contact: "Greet Lindeboog", work: ["ib"] },
  company("1070", "Eetcafé De Gouden Lepel", "degoudenlepel.example", "Sem Lepelaar", "btw", "jr"),
  company("1074", "Drukkerij Inktvis BV", "drukkerijinktvis.example", "Olga Inktvis", "vpb", "jr"),
  company("1081", "Fysiotherapie Veerkracht", "fysioveerkracht.example", "Daan Veer", "jr", "btw"),
  company("1086", "Transportbedrijf Kilometer BV", "kilometertransport.example", "Henk Meter", "advies", "jr"),
]

/** What someone has open while working on a service: program, file, and what they write with the time. */
const files = {
  jr: [["EXCEL", "Jaarrekening {y} {n}.xlsx", "Excel"], ["EXCEL", "Kolommenbalans {y} {n}.xlsx", "Excel"], ["WINWORD", "Toelichting jaarrekening {y}.docx", "Word"]],
  btw: [["EXCEL", "Btw-aansluiting kwartaal {y}.xlsx", "Excel"], ["AcroRd32", "Inkoopfacturen kwartaal {y}.pdf", "Adobe Acrobat Reader"]],
  vpb: [["EXCEL", "Vpb-aangifte {y} berekening.xlsx", "Excel"], ["WINWORD", "Vpb {y} aandachtspunten.docx", "Word"]],
  ib: [["AcroRd32", "IB-aangifte {y} jaaropgaven.pdf", "Adobe Acrobat Reader"], ["EXCEL", "IB-aangifte {y} box 3.xlsx", "Excel"]],
  advies: [["WINWORD", "Advies {y} memo.docx", "Word"], ["EXCEL", "Advies {y} scenario's.xlsx", "Excel"]],
}
export const texts = {
  jr: ["Balansposten gecontroleerd", "Concept jaarrekening bijgewerkt", "Afschrijvingen verwerkt"],
  btw: ["Btw-aansluiting gemaakt", "Facturen gecontroleerd"], vpb: ["Fiscale winst berekend", "Aangifte voorbereid"],
  ib: ["Jaaropgaven verwerkt", "Box 3 nagerekend"], advies: ["Memo uitgewerkt", "Scenario's doorgerekend"],
}

/** Year of the work: the annual work is about last year, VAT and advice about the year of that day. */
export const yearOf = (service, now) => (["btw", "advies"].includes(service) ? now : now - 1)

const folder = (c) => `${c.number} ${c.name}`
export function documents(clientNumber, service, year) {
  const c = clients.find((x) => x.number === clientNumber)
  return files[service].map(([app, file, program]) => {
    const name = file.replace("{y}", year).replace("{n}", c.number)
    return { source: "Desktop", app, title: `${name} - ${program}`, reference: `K:\\Klanten\\${folder(c)}\\${year}\\${name}`, signals: [`client:${c.number}`] }
  })
}
const desk = (app, title) => ({ source: "Desktop", app, title })
const page = (title, reference) => ({ source: "Browser", app: "Chrome", title, reference })
export const extra = {
  mail: desk("OUTLOOK", "Postvak IN - Zonnedauw - Outlook"),
  meeting: desk("ms-teams", "Teamoverleg maandplanning | Microsoft Teams"),
  webinar: desk("ms-teams", "Webinar Actualiteiten box 3 | Microsoft Teams"),
  concept: desk("EXCEL", "Kolommenbalans concept v3.xlsx - Excel"),
  register: page("Handelsregister | KVK", "https://www.kvk.nl/zoeken/"),
  taxes: page("Voorlopige aanslag | Belastingdienst", "https://www.belastingdienst.nl/wps/wcm/connect/nl/voorlopige-aanslag/voorlopige-aanslag"),
  browsing: { source: "Browser", app: "Chrome", title: "Other browsing" },
}
/** Which internal category time without a client goes to; what is not here was not work. */
export const internal = { [extra.mail.title]: "kantoor", [extra.meeting.title]: "overleg", [extra.webinar.title]: "opleiding" }

// [minutes, client, service] or [minutes, something from "extra"]. "-" is a break.
const usual = {
  lisa: [
    [[12, "mail"], [74, "1041", "jr"], [38, "1048", "btw"], [55, "1062", "ib"], [35, "-"], [92, "1041", "jr"], [47, "1070", "btw"], [51, "1066", "ib"], [22, "meeting"]],
    [[9, "mail"], [66, "1057", "advies"], [81, "1053", "jr"], [40, "-"], [44, "1048", "btw"], [97, "1041", "jr"], [58, "webinar"]],
    [[14, "mail"], [88, "1053", "jr"], [52, "1070", "btw"], [38, "-"], [103, "1057", "vpb"], [6, "browsing"], [64, "1062", "ib"], [31, "1041", "btw"]],
  ],
  tom: [
    [[11, "mail"], [95, "1074", "vpb"], [48, "1081", "btw"], [42, "-"], [110, "1086", "jr"], [63, "1081", "jr"], [22, "meeting"]],
    [[16, "mail"], [72, "1086", "advies"], [84, "1074", "jr"], [37, "-"], [90, "1081", "jr"], [8, "browsing"], [71, "1074", "vpb"]],
  ],
  sanne: [
    [[21, "mail"], [62, "1048", "btw"], [57, "1070", "btw"], [45, "-"], [49, "1081", "btw"], [66, "1053", "btw"], [22, "meeting"]],
    [[25, "mail"], [54, "1041", "btw"], [70, "1066", "ib"], [41, "-"], [58, "1070", "jr"], [58, "webinar"]],
  ],
  mark: [
    [[28, "mail"], [77, "1086", "advies"], [45, "-"], [82, "1057", "advies"], [22, "meeting"], [68, "1074", "jr"]],
    [[31, "mail"], [93, "1057", "vpb"], [44, "-"], [61, "1041", "jr"], [55, "1086", "advies"]],
  ],
}
export const starts = { lisa: "08:42", tom: "09:04", sanne: "08:31", mark: "08:15" }
export const dayOf = (id, n) => usual[id][n % usual[id].length]

/** Yesterday, still open in Lisa's inbox: sure ones, one to check, one without a client, and time that was no client work. */
export const openDay = [
  [11, "mail"], [52, "1041", "jr"], [6, "register"], [27, "1041", "jr"], [7, "browsing"], [38, "1057", "advies"], [24, "meeting"], [49, "1062", "ib"],
  [36, "-"], [41, "1048", "btw"], [26, "concept"], [44, "1053", "jr"], [33, "1070", "btw"], [9, "taxes"], [58, "webinar"],
]
export const returned = { who: "tom", client: "1086", note: "Kun je dit splitsen? Volgens mij hoort een deel bij de jaarrekening." }
