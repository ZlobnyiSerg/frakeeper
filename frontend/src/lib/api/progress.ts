import { HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr'

export function watchProgress(
  headers: Record<string, string>,
  onProgress: (batchId: number, version: number) => void,
  onConnection: (connected: boolean) => void
) {
  const hub = new HubConnectionBuilder()
    .withUrl('/hubs/progress', { headers })
    .configureLogging(LogLevel.None)
    .withAutomaticReconnect([0, 2_000, 6_000, 15_000])
    .build()

  let disposed = false
  let timer: ReturnType<typeof setTimeout>
  function retry() {
    if (disposed) return
    onConnection(false)
    clearTimeout(timer)
    timer = setTimeout(start, 30_000)
  }
  async function start() {
    if (disposed || hub.state !== HubConnectionState.Disconnected) return
    try {
      await hub.start()
      if (!disposed) onConnection(true)
    } catch {
      retry()
    }
  }

  hub.on('progress', ({ batchId, version }: { batchId: number; version: number }) => {
    if (!disposed) onProgress(batchId, version)
  })
  hub.onreconnecting(() => { if (!disposed) onConnection(false) })
  hub.onreconnected(() => { if (!disposed) onConnection(true) })
  hub.onclose(retry)
  void start()
  return () => {
    disposed = true
    clearTimeout(timer)
    void hub.stop().catch(() => undefined)
  }
}
