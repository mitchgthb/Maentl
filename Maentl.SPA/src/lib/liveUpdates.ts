import { useEffect, useRef, useState } from "react"
import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from "@microsoft/signalr"

/**
 * Live updates from the API (SignalR, /hubs/work). One connection for the whole app, opened while
 * a page listens and closed when none does. It uses the session cookie like every other request;
 * no token is involved. The server only sends to the signed-in user's own group, and only says
 * which days changed, never what was captured.
 */

export interface ActivityChanged {
  /** Firm days (yyyy-MM-dd) that got new activity. */
  days: string[]
}

let connection: HubConnection | null = null
let listeners = 0
const stateListeners = new Set<(live: boolean) => void>()

const notifyState = () => {
  const live = connection?.state === HubConnectionState.Connected
  stateListeners.forEach((l) => l(live))
}

function open(): HubConnection {
  if (!connection) {
    connection = new HubConnectionBuilder()
      // The CSRF header goes on the HTTP requests (negotiate, long polling); WebSockets cannot carry it and need none.
      .withUrl("/hubs/work", { headers: { "X-CSRF": "1" }, withCredentials: true })
      // A few retries after a dropped connection; after that the page's Refresh button still works.
      .withAutomaticReconnect([0, 2_000, 10_000, 30_000])
      .configureLogging(LogLevel.Warning)
      .build()
    connection.onreconnecting(notifyState)
    connection.onreconnected(notifyState)
    connection.onclose(notifyState)
  }
  if (connection.state === HubConnectionState.Disconnected) {
    connection.start().then(notifyState, notifyState)
  }
  return connection
}

function close() {
  const c = connection
  connection = null
  void c?.stop()
}

/** Calls `onChange` when new activity arrives for the signed-in user; returns whether updates are live. */
export function useActivityChanged(onChange: (event: ActivityChanged) => void): boolean {
  const latest = useRef(onChange)
  useEffect(() => {
    latest.current = onChange
  }, [onChange])
  const [live, setLive] = useState(false)

  useEffect(() => {
    listeners++
    const c = open()
    const handler = (event: ActivityChanged) => latest.current(event)
    c.on("activityChanged", handler)
    stateListeners.add(setLive)
    notifyState() // the connection may already be open for another page
    return () => {
      c.off("activityChanged", handler)
      stateListeners.delete(setLive)
      if (--listeners === 0) close()
    }
  }, [])

  return live
}
