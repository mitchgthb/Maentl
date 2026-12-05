// The parts of the WebExtension API this extension uses, typed by hand: no third-party type
// package. Chrome (MV3) and Firefox both return promises from these calls; Firefox exposes them
// as `browser`, Chrome as `chrome` (see src/browser.ts).

declare namespace WebExt {
  interface Event<T extends (...args: never[]) => unknown> {
    addListener(callback: T): void
  }

  interface Tab {
    id?: number
    windowId: number
    active: boolean
    incognito: boolean
    url?: string
    title?: string
  }

  interface Window {
    id?: number
    focused: boolean
    incognito: boolean
  }

  interface StorageArea {
    get(keys?: string | string[] | null): Promise<Record<string, unknown>>
    set(items: Record<string, unknown>): Promise<void>
    remove(keys: string | string[]): Promise<void>
  }

  interface Alarm {
    name: string
  }

  type IdleState = "active" | "idle" | "locked"

  interface Api {
    runtime: {
      onInstalled: Event<() => void>
      onStartup: Event<() => void>
      onMessage: Event<(message: unknown, sender: unknown, sendResponse: (response: unknown) => void) => boolean | undefined | Promise<unknown>>
      sendMessage(message: unknown): Promise<unknown>
      getManifest(): { version: string }
    }
    tabs: {
      query(query: { active?: boolean; windowId?: number; lastFocusedWindow?: boolean }): Promise<Tab[]>
      onActivated: Event<(info: { tabId: number; windowId: number }) => void>
      onUpdated: Event<(tabId: number, change: { url?: string; title?: string; status?: string }, tab: Tab) => void>
      create(props: { url: string }): Promise<Tab>
    }
    windows: {
      WINDOW_ID_NONE: number
      getLastFocused(options?: { populate?: boolean }): Promise<Window>
      onFocusChanged: Event<(windowId: number) => void>
    }
    idle: {
      queryState(detectionIntervalInSeconds: number): Promise<IdleState>
      setDetectionInterval(seconds: number): void
      onStateChanged: Event<(state: IdleState) => void>
    }
    alarms: {
      create(name: string, info: { periodInMinutes: number; delayInMinutes?: number }): Promise<void> | void
      onAlarm: Event<(alarm: Alarm) => void>
    }
    storage: {
      local: StorageArea
      session: StorageArea
    }
    permissions: {
      request(permissions: { origins: string[] }): Promise<boolean>
      contains(permissions: { origins: string[] }): Promise<boolean>
      remove(permissions: { origins: string[] }): Promise<boolean>
      onAdded: { addListener(listener: (permissions: { origins?: string[] }) => void): void }
    }
    action: {
      setBadgeText(details: { text: string }): Promise<void>
      setBadgeBackgroundColor(details: { color: string }): Promise<void>
      setTitle(details: { title: string }): Promise<void>
    }
  }
}

declare const chrome: WebExt.Api | undefined
declare const browser: WebExt.Api | undefined
