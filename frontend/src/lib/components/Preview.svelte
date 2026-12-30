<script lang="ts">
  import { Film, ImageOff } from '@lucide/svelte'
  import { previewUrl } from '../api/client'
  interface Props {
    assetId: number | null
    ready?: boolean
    video?: boolean
    alt?: string
  }
  let { assetId, ready = true, video = false, alt = '' }: Props = $props()
  let failed = $state<number | null>(null)
</script>

{#if assetId && ready && failed !== assetId}
  <img src={previewUrl(assetId)} {alt} loading="lazy" decoding="async" draggable="false" onerror={() => failed = assetId} />
{:else}
  <span class="placeholder" aria-label="Нет превью" role="img">
    {#if video}<Film size={24}/>{:else}<ImageOff size={23}/>{/if}
  </span>
{/if}

<style>
  img, .placeholder { display: block; width: 100%; height: 100%; object-fit: cover; background: var(--raised); }
  .placeholder { display: grid; place-items: center; color: var(--quiet); }
</style>
