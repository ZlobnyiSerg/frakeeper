// Use the native top layer so nested dialogs trap focus and restore it to the invoker.
export function showDialog(node: HTMLDialogElement) {
  node.showModal()
  return () => node.close()
}
