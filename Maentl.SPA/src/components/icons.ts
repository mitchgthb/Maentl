import { createElement, type FC, type SVGProps } from "react"

/** Midiora's own icons: solid shapes in one colour, like the man in the logo. Plain signs (arrows, plus, cross, check mark) come from lucide-react. */
export type Icon = FC<SVGProps<SVGSVGElement>>

/** Shapes on a 24 by 24 field. Within one path, a shape inside another is a hole. */
const icon = (name: string, paths: string[], rotate?: number): Icon => {
  const Drawn: Icon = (props) =>
    createElement(
      "svg",
      { xmlns: "http://www.w3.org/2000/svg", viewBox: "0 0 24 24", width: 24, height: 24, fill: "currentColor", fillRule: "evenodd", "aria-hidden": true, ...props },
      createElement("g", rotate ? { transform: `rotate(${rotate} 12 12)` } : null, ...paths.map((d) => createElement("path", { key: d, d }))),
    )
  Drawn.displayName = name
  return Drawn
}

export const InboxIcon = icon("InboxIcon", [
  "M6 2.5H18V10H16L14.4 12.6H9.6L8 10H6zM8.3 5h7.4v1.4h-7.4zM8.3 7.8h7.4v1.4h-7.4z",
  "M1.5 11.5H7.1L8.7 14.1H15.3L16.9 11.5H22.5V21.5H1.5z",
])

export const PocketWatchIcon = icon("PocketWatchIcon", [
  "M12 .6A2.6 2.6 0 0 1 13.4 5.3H14.8V7A8.2 8.2 0 1 1 9.2 7V5.3H10.6A2.6 2.6 0 0 1 12 .6zM10.8 3.2a1.2 1.2 0 1 0 2.4 0a1.2 1.2 0 1 0 -2.4 0zM11.2 9V15L15.4 17.4L16.2 16L12.8 14.05V9z",
])

export const PeopleIcon = icon("PeopleIcon", [
  "M4.3 7.7a4.1 4.7 0 1 0 8.2 0a4.1 4.7 0 1 0 -8.2 0z",
  "M1.2 21.5V18.4C1.2 16 3 14.7 5.4 14.2L8.4 16.6L11.4 14.2C13.8 14.7 15.6 16 15.6 18.4V21.5z",
  "M14.2 8.8a3.1 3.6 0 1 0 6.2 0a3.1 3.6 0 1 0 -6.2 0z",
  "M17 21.5V18.2C17 16.5 16.3 15.2 15.2 14.3C19.6 13.8 22.8 15.2 22.8 18.4V21.5z",
])

export const LedgerIcon = icon("LedgerIcon", [
  "M4.5 1.8H6.6V22.2H4.5A1.2 1.2 0 0 1 3.3 21V3A1.2 1.2 0 0 1 4.5 1.8z",
  "M8 1.8H19.5A1.2 1.2 0 0 1 20.7 3V21A1.2 1.2 0 0 1 19.5 22.2H8zM10.6 5.5h7.5v5h-7.5z",
  "M12 7.3h4.7v1.4h-4.7z",
])

export const ChecklistIcon = icon("ChecklistIcon", [
  "M4.5 3h15a1 1 0 0 1 1 1v17.5a1 1 0 0 1 -1 1h-15a1 1 0 0 1 -1 -1v-17.5a1 1 0 0 1 1 -1zM7.3 3h9.4v3.3h-9.4zM5.47 11.53L7.63 13.69L10.86 10.1L9.74 9.1L7.57 11.51L6.53 10.47zM12 10.4h5.8v1.6h-5.8zM5.47 17.53L7.63 19.69L10.86 16.1L9.74 15.1L7.57 17.51L6.53 16.47zM12 16.4h5.8v1.6h-5.8z",
  "M9.1 1.2h5.8a0.6 0.6 0 0 1 0.6 0.6v2.6a0.6 0.6 0 0 1 -0.6 0.6h-5.8a0.6 0.6 0 0 1 -0.6 -0.6v-2.6a0.6 0.6 0 0 1 0.6 -0.6z",
])

export const StampIcon = icon("StampIcon", [
  "M8.1 5.3a3.9 3.9 0 1 0 7.8 0a3.9 3.9 0 1 0 -7.8 0z",
  "M10.4 8L13.6 8L14.8 13.5L9.2 13.5z",
  "M4.5 12.8h15a1 1 0 0 1 1 1v2.8a1 1 0 0 1 -1 1h-15a1 1 0 0 1 -1 -1v-2.8a1 1 0 0 1 1 -1z",
  "M3.5 19.6h17v2.2h-17z",
])

export const ChartIcon = icon("ChartIcon", [
  "M2.5 12h5v9.5h-5z",
  "M9.5 7h5v14.5h-5z",
  "M16.5 2.5h5v19h-5z",
])

export const GearIcon = icon("GearIcon", [
  "M10.22 4.3L10.29 1.23L13.71 1.23L13.78 4.3L16.19 5.3L18.41 3.18L20.82 5.59L18.7 7.81L19.7 10.22L22.77 10.29L22.77 13.71L19.7 13.78L18.7 16.19L20.82 18.41L18.41 20.82L16.19 18.7L13.78 19.7L13.71 22.77L10.29 22.77L10.22 19.7L7.81 18.7L5.59 20.82L3.18 18.41L5.3 16.19L4.3 13.78L1.23 13.71L1.23 10.29L4.3 10.22L5.3 7.81L3.18 5.59L5.59 3.18L7.81 5.3zM8.4 12a3.6 3.6 0 1 0 7.2 0a3.6 3.6 0 1 0 -7.2 0z",
])

export const FoldMenuIcon = icon("FoldMenuIcon", [
  "M3.5 3h17a1.5 1.5 0 0 1 1.5 1.5v15a1.5 1.5 0 0 1 -1.5 1.5h-17a1.5 1.5 0 0 1 -1.5 -1.5v-15a1.5 1.5 0 0 1 1.5 -1.5zM7.6 3h1.5v18h-1.5zM16.33 7.63L11.96 12L16.33 16.37L17.67 15.03L14.64 12L17.67 8.97z",
])

export const UnfoldMenuIcon = icon("UnfoldMenuIcon", [
  "M3.5 3h17a1.5 1.5 0 0 1 1.5 1.5v15a1.5 1.5 0 0 1 -1.5 1.5h-17a1.5 1.5 0 0 1 -1.5 -1.5v-15a1.5 1.5 0 0 1 1.5 -1.5zM7.6 3h1.5v18h-1.5zM13.03 8.97L16.06 12L13.03 15.03L14.37 16.37L18.74 12L14.37 7.63z",
])

export const PersonIcon = icon("PersonIcon", [
  "M7.4 7.2a4.6 5.2 0 1 0 9.2 0a4.6 5.2 0 1 0 -9.2 0z",
  "M2.8 22V18.6C2.8 15.6 5.2 14 8.3 13.5L12 16.2L15.7 13.5C18.8 14 21.2 15.6 21.2 18.6V22z",
])

export const KeyIcon = icon("KeyIcon", [
  "M0.2 12a5.2 5.2 0 1 0 10.4 0a5.2 5.2 0 1 0 -10.4 0zM3.2 12a2.2 2.2 0 1 0 4.4 0a2.2 2.2 0 1 0 -4.4 0z",
  "M10 10.7h12.5v2.6h-12.5z",
  "M15.6 13h2.3v3.4h-2.3z",
  "M19.8 13h2.7v4.4h-2.7z",
], -45)

export const LaptopIcon = icon("LaptopIcon", [
  "M4.8 3.8h14.4a1 1 0 0 1 1 1v9.7a1 1 0 0 1 -1 1h-14.4a1 1 0 0 1 -1 -1v-9.7a1 1 0 0 1 1 -1z",
  "M1.2 17H22.8V18.5A1.8 1.8 0 0 1 21 20.3H3A1.8 1.8 0 0 1 1.2 18.5z",
])

export const ShieldCheckIcon = icon("ShieldCheckIcon", [
  "M12 1.5L21 4.6V11.5C21 17 17 20.8 12 22.6C7 20.8 3 17 3 11.5V4.6zM6.89 12.51L10.85 16.46L17.15 9.26L15.65 7.94L10.75 13.54L8.31 11.09z",
])

export const ShieldAlertIcon = icon("ShieldAlertIcon", [
  "M12 1.5L21 4.6V11.5C21 17 17 20.8 12 22.6C7 20.8 3 17 3 11.5V4.6zM10.9 6h2.2v7.2h-2.2zM10.6 16.4a1.4 1.4 0 1 0 2.8 0a1.4 1.4 0 1 0 -2.8 0z",
])

export const TargetIcon = icon("TargetIcon", [
  "M1.5 12a10.5 10.5 0 1 0 21 0a10.5 10.5 0 1 0 -21 0zM4.4 12a7.6 7.6 0 1 0 15.2 0a7.6 7.6 0 1 0 -15.2 0zM7.3 12a4.7 4.7 0 1 0 9.4 0a4.7 4.7 0 1 0 -9.4 0z",
])

export const OverviewIcon = icon("OverviewIcon", [
  "M2.5 2.5h8.5v11h-8.5z",
  "M13 2.5h8.5v6.5h-8.5z",
  "M13 11h8.5v10.5h-8.5z",
  "M2.5 15.5h8.5v6h-8.5z",
])

export const CalendarIcon = icon("CalendarIcon", [
  "M6.2 1.5h2.4v4h-2.4z",
  "M15.4 1.5h2.4v4h-2.4z",
  "M2.5 4h19v4.6h-19z",
  "M2.5 10h19v12h-19zM6 12.4h2.8v2.8h-2.8zM10.6 12.4h2.8v2.8h-2.8zM15.2 12.4h2.8v2.8h-2.8zM6 17h2.8v2.8h-2.8zM10.6 17h2.8v2.8h-2.8z",
])

export const FlaskIcon = icon("FlaskIcon", [
  "M8.5 1.5H15.5V3.8H14.4V9L21.3 20.2A1.5 1.5 0 0 1 20 22.5H4A1.5 1.5 0 0 1 2.7 20.2L9.6 9V3.8H8.5zM8.2 17.6a1.6 1.6 0 1 0 3.2 0a1.6 1.6 0 1 0 -3.2 0zM12.4 14a1.2 1.2 0 1 0 2.4 0a1.2 1.2 0 1 0 -2.4 0z",
])

export const DownloadIcon = icon("DownloadIcon", [
  "M10.2 2H13.8V9H18.5L12 15.5L5.5 9H10.2z",
  "M2 15H5V19H19V15H22V22H2z",
])

export const UploadIcon = icon("UploadIcon", [
  "M12 2L18.5 8.5H13.8V15.5H10.2V8.5H5.5z",
  "M2 15H5V19H19V15H22V22H2z",
])

export const SlidersIcon = icon("SlidersIcon", [
  "M2 3.7h10.8v2h-10.8z",
  "M14 1.7h3.4v6h-3.4z",
  "M18.6 3.7h3.4v2h-3.4z",
  "M2 11h3.6v2h-3.6z",
  "M6.8 9h3.4v6h-3.4z",
  "M11.4 11h10.6v2h-10.6z",
  "M2 18.3h8.8v2h-8.8z",
  "M12 16.3h3.4v6h-3.4z",
  "M16.6 18.3h5.4v2h-5.4z",
])

export const TeamsIcon = icon("TeamsIcon", [
  "M8.3 2h7.4v6h-7.4z",
  "M1.5 16h7.4v6h-7.4z",
  "M15.1 16h7.4v6h-7.4z",
  "M11 8h2v3.5h-2z",
  "M4.2 11h15.6v2h-15.6z",
  "M4.2 11h2v5h-2z",
  "M17.8 11h2v5h-2z",
])

export const TagIcon = icon("TagIcon", [
  "M2 2H11.5L22.5 13L13 22.5L2 11.5zM5 6.9a1.9 1.9 0 1 0 3.8 0a1.9 1.9 0 1 0 -3.8 0z",
])

export const CloudIcon = icon("CloudIcon", [
  "M1.6 14.6a5 5 0 1 0 10 0a5 5 0 1 0 -10 0z",
  "M6.8 10.8a6.2 6.2 0 1 0 12.4 0a6.2 6.2 0 1 0 -12.4 0z",
  "M13.7 15.1a4.5 4.5 0 1 0 9 0a4.5 4.5 0 1 0 -9 0z",
  "M6.6 13h11.6v6.6h-11.6z",
])

export const ScrollIcon = icon("ScrollIcon", [
  "M4.1 1.8h15.8a1.6 1.6 0 0 1 1.6 1.6v0.4a1.6 1.6 0 0 1 -1.6 1.6h-15.8a1.6 1.6 0 0 1 -1.6 -1.6v-0.4a1.6 1.6 0 0 1 1.6 -1.6z",
  "M5 6.7h14v10.6h-14zM7.6 9h8.8v1.5h-8.8zM7.6 13h8.8v1.5h-8.8z",
  "M4.1 18.6h15.8a1.6 1.6 0 0 1 1.6 1.6v0.4a1.6 1.6 0 0 1 -1.6 1.6h-15.8a1.6 1.6 0 0 1 -1.6 -1.6v-0.4a1.6 1.6 0 0 1 1.6 -1.6z",
])

export const ComputerIcon = icon("ComputerIcon", [
  "M2 2.8h20v10.8h-20z",
  "M2 15h20v2.4h-20z",
  "M10.2 17h3.6v3h-3.6z",
  "M6.8 19.6h10.4v2.2h-10.4z",
])

export const GlobeIcon = icon("GlobeIcon", [
  "M1.7 12a10.3 10.3 0 1 0 20.6 0a10.3 10.3 0 1 0 -20.6 0zM6.6 12a5.4 10.3 0 1 0 10.8 0a5.4 10.3 0 1 0 -10.8 0zM8.1 12a3.9 9 0 1 0 7.8 0a3.9 9 0 1 0 -7.8 0zM1.75 11.3h4.75v1.4h-4.75zM8.2 11.3h7.6v1.4h-7.6zM17.5 11.3h4.75v1.4h-4.75z",
])

export const MailIcon = icon("MailIcon", [
  "M2 4H22L12 12.2z",
  "M1.5 5.6L12 14.3L22.5 5.6V20.3H1.5z",
])

export const TelephoneIcon = icon("TelephoneIcon", [
  "M1.8 9C1.8 1.8 22.2 1.8 22.2 9V10.8H16.8V8.4C14.2 7.6 9.8 7.6 7.2 8.4V10.8H1.8z",
  "M8.6 10H15.4L20.8 18.5V21.8H3.2V18.5zM9.1 16a2.9 2.9 0 1 0 5.8 0a2.9 2.9 0 1 0 -5.8 0z",
])

export const PencilIcon = icon("PencilIcon", [
  "M9.2 0.2h5.6v2.6h-5.6z",
  "M9.2 4h5.6v12.6h-5.6z",
  "M9.2 17.9L14.8 17.9L12 24z",
], 45)

export const SpreadsheetIcon = icon("SpreadsheetIcon", [
  "M4 1.5H13.5V8H20V22.5H4zM6.8 11h4.4v2.6h-4.4zM6.8 15.8h4.4v2.6h-4.4zM12.6 11h4.4v2.6h-4.4zM12.6 15.8h4.4v2.6h-4.4z",
  "M15 1.5L20 6.5H15z",
])

export const DocumentIcon = icon("DocumentIcon", [
  "M4 1.5H13.5V8H20V22.5H4zM7 11h10v1.6h-10zM7 14.4h10v1.6h-10zM7 17.8h6v1.6h-6z",
  "M15 1.5L20 6.5H15z",
])

export const PuzzleIcon = icon("PuzzleIcon", [
  "M2.5 7H7.6A2.9 2.9 0 1 1 11.9 7H17V11.9A2.9 2.9 0 1 1 17 16.4V21.5H2.5V16.6A2.6 2.6 0 1 0 2.5 11.8z",
])

export const SmartphoneIcon = icon("SmartphoneIcon", [
  "M7.6 1.3h8.8a1.8 1.8 0 0 1 1.8 1.8v17.8a1.8 1.8 0 0 1 -1.8 1.8h-8.8a1.8 1.8 0 0 1 -1.8 -1.8v-17.8a1.8 1.8 0 0 1 1.8 -1.8zM5.8 16.6h12.4v1.2h-12.4zM10.9 20.2a1.1 1.1 0 1 0 2.2 0a1.1 1.1 0 1 0 -2.2 0z",
])

export const BinIcon = icon("BinIcon", [
  "M8.3 1.6h7.4v3h-7.4z",
  "M3 4.2h18v2.8h-18z",
  "M4.5 8.5H19.5L18.3 22.5H5.7zM8.7 11h1.8v8.6h-1.8zM13.5 11h1.8v8.6h-1.8z",
])

export const FlagIcon = icon("FlagIcon", [
  "M3.3 1.5h2.7v21h-2.7z",
  "M7.4 2.8H21.5L18 8.2L21.5 13.6H7.4z",
])

export const LanguageIcon = icon("LanguageIcon", [
  "M2 2H22V17.5H12L6.3 22.6V17.5H2zM8.86 14.99L12 8.1L15.14 14.99L16.86 14.21L12 3.5L7.14 14.21zM10.6 11.2h2.8v1.5h-2.8z",
])

export const PauseIcon = icon("PauseIcon", [
  "M4.8 3h5.2v18h-5.2z",
  "M14 3h5.2v18h-5.2z",
])

export const PlayIcon = icon("PlayIcon", [
  "M5 2.3L21.5 12L5 21.7z",
])

export const SignOutIcon = icon("SignOutIcon", [
  "M2.5 2h10.5v20h-10.5zM8.5 12a1.3 1.3 0 1 0 2.6 0a1.3 1.3 0 1 0 -2.6 0z",
  "M14.5 10.6h4v2.8h-4z",
  "M17.6 6.6L23.2 12L17.6 17.4z",
])

export const CopyIcon = icon("CopyIcon", [
  "M2.5 1.5H16V6H6.5V16.5H2.5z",
  "M8 7.5h13.5v15h-13.5z",
])

export const ScissorsIcon = icon("ScissorsIcon", [
  "M1.5 18a4.1 4.1 0 1 0 8.2 0a4.1 4.1 0 1 0 -8.2 0zM3.8 18a1.8 1.8 0 1 0 3.6 0a1.8 1.8 0 1 0 -3.6 0z",
  "M14.3 18a4.1 4.1 0 1 0 8.2 0a4.1 4.1 0 1 0 -8.2 0zM16.6 18a1.8 1.8 0 1 0 3.6 0a1.8 1.8 0 1 0 -3.6 0z",
  "M6.9 14.6L9.6 15.4L18.6 2.4L17 1.2z",
  "M17.1 14.6L14.4 15.4L5.4 2.4L7 1.2z",
])
