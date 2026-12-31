import { createElement, Fragment, type ReactNode } from "react"
import { translated } from "./i18n.ts"

/** Like tr, for a sentence with a link or other element in it: {0}, {1}, … are the elements. */
export const trNodes = (text: string, ...nodes: ReactNode[]): ReactNode[] =>
  // Split on a group: the texts are at the even places, the numbers at the odd ones.
  translated(text)
    .split(/\{(\d)\}/)
    .map((part, i) => createElement(Fragment, { key: i }, i % 2 === 0 ? part : nodes[Number(part)]))
