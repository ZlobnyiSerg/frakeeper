<script lang="ts">
  import type { Snippet } from 'svelte'
  import { showDialog } from './dialog'
  import { X } from '@lucide/svelte'

  interface Props {
    title: string
    children: Snippet
    onclose: () => void
    blockClose?: boolean
    wide?: boolean
  }
  let { title, children, onclose, blockClose = false, wide = false }: Props = $props()

  function cancel(event: Event) {
    event.preventDefault()
    if (!blockClose) onclose()
  }
</script>

<dialog {@attach showDialog} aria-label={title} oncancel={cancel} class={{ wide }}>
  <div class="between">
    <h2>{title}</h2>
    <button class="icon flat" aria-label="Закрыть" onclick={onclose} disabled={blockClose}><X size={20}/></button>
  </div>
  {@render children()}
</dialog>

<style>
  dialog {
    width: min(440px, 94vw);
    max-width: 100vw;
    max-height: 92svh;
    padding: 21px 24px 24px;
    background: var(--pane);
    color: var(--text);
    border-radius: 17px;
    border: 1px solid var(--strong);
    box-shadow: 0 16px 70px #0006;
    scrollbar-width: thin;
    overscroll-behavior: contain;
  }
  dialog.wide { width: min(620px, 94vw); }
  dialog::backdrop { background: #070a0cca; backdrop-filter: blur(5px); }
  .between { margin: -4px -6px 16px 0; }
  @media (max-width: 520px) { dialog { padding: 16px; } }
</style>
