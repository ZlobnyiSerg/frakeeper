<script lang="ts">
  import { onMount } from 'svelte'
  import { Check, Copy, ExternalLink, Link2, LockKeyhole, Unlink } from '@lucide/svelte'
  import type { Album, AlbumShare, ShareMode } from '../../lib/api/contracts'
  import { failure } from '../../lib/format'
  import { getWorkspace } from '../../lib/workspace.svelte'
  import Modal from '../../lib/components/Modal.svelte'

  let { album, onclose }: { album: Album; onclose: () => void } = $props()
  const { client } = getWorkspace()
  let share = $state.raw<AlbumShare | null>(null)
  let mode = $state<ShareMode>('Link')
  let password = $state('')
  let includeVideos = $state(false)
  let busy = $state(false)
  let editing = $state(false)
  let copied = $state(false)
  let error = $state('')
  let address = $derived(share?.url ? new URL(share.url, location.origin).href : '')

  function show(value: AlbumShare) {
    share = value
    mode = value.passwordProtected ? 'Password' : 'Link'
    includeVideos = value.includeVideos
    editing = !value.url
    copied = false
    password = ''
    error = ''
  }

  async function load() {
    try { show(await client.albumShare(album.id)) }
    catch (e) { error = failure(e) }
  }

  async function save(next: ShareMode) {
    if (!share || busy) return
    busy = true
    try {
      show(await client.setAlbumShare(album.id, share.version, next, next !== 'Private' && includeVideos,
        next === 'Password' ? password : undefined))
    } catch (e) { error = failure(e) }
    finally { busy = false }
  }

  async function copy() {
    try {
      await navigator.clipboard.writeText(address)
      copied = true
    } catch {
      error = 'Нажмите на адрес и скопируйте его вручную.'
    }
  }

  onMount(() => { void load() })
</script>

<Modal title="Доступ к альбому" {onclose} blockClose={busy}>
  <p class="album-name">{album.name}</p>
  {#if error}<p role="alert" class="bad">{error} <button class="link" onclick={load}>Обновить</button></p>{/if}
  {#if share && editing}
    <form class="stack" onsubmit={event => { event.preventDefault(); void save(mode) }}>
      <div class="modes">
        <button type="button" class="btn" aria-pressed={mode === 'Link'} onclick={() => mode = 'Link'}>
          <Link2 size={16}/>По ссылке
        </button>
        <button type="button" class="btn" aria-pressed={mode === 'Password'} onclick={() => mode = 'Password'}>
          <LockKeyhole size={16}/>С паролем
        </button>
      </div>
      {#if mode === 'Password'}
        <label class="field">Пароль для гостей
          <input type="password" autocomplete="new-password" placeholder="Не менее 8 символов"
            bind:value={password} minlength="8" maxlength="512" required/>
        </label>
      {:else}
        <p>Альбом увидит каждый, у кого есть ссылка.</p>
      {/if}
      <p class="muted">Гости увидят название, уменьшенные фото и постеры. Изменения состава альбома будут видны сразу.</p>
      <label class="video">
        <input type="checkbox" bind:checked={includeVideos}/>
        Открыть исходные MP4 со звуком и метаданными
      </label>
      {#if share.url}<p class="warn">Старая ссылка и выданный по ней доступ перестанут действовать.</p>{/if}
      <button class="btn primary" disabled={busy || (mode === 'Password' && (password.length < 8 || !password.trim()))}>
        {share.url ? 'Заменить ссылку' : 'Создать ссылку'}
      </button>
      {#if share.url}
        <button type="button" class="link" disabled={busy} onclick={() => share && show(share)}>Отмена</button>
      {/if}
    </form>
  {:else if share}
    <div class="stack">
      <div class="between">
        <span class="row accent">
          {#if share.passwordProtected}<LockKeyhole size={16}/>Ссылка с паролем{:else}<Link2 size={16}/>Доступ по ссылке{/if}
        </span>
        <a class="link" href={address} target="_blank" rel="noreferrer">Открыть <ExternalLink size={14}/></a>
      </div>
      <input aria-label="Ссылка на альбом" readonly value={address} onfocus={event => event.currentTarget.select()}/>
      {#if share.url?.startsWith('/')}
        <p class="muted">Ссылка использует текущий адрес сервера. Для внешнего доступа настройте отдельный HTTPS-домен.</p>
      {/if}
      {#if share.includeVideos}<p class="warn">Доступны исходные MP4 со звуком и метаданными.</p>{/if}
      <button class="btn primary" onclick={copy}>
        {#if copied}<Check size={16}/>Скопировано{:else}<Copy size={16}/>Скопировать ссылку{/if}
      </button>
      <div class="between">
        <button class="link" disabled={busy} onclick={() => editing = true}>Изменить доступ</button>
        <button class="link danger" disabled={busy} onclick={() => save('Private')}><Unlink size={15}/>Закрыть доступ</button>
      </div>
    </div>
  {:else if !error}
    <p role="status">Проверяем настройки…</p>
  {/if}
</Modal>

<style>
  .album-name { margin: -8px 0 20px; color: var(--muted); }
  .modes { display: grid; grid-template-columns: repeat(2, 1fr); gap: 8px; }
  .modes [aria-pressed='true'] { color: var(--accent); background: var(--accent-wash); border-color: var(--accent); }
  .video { display: flex; gap: 10px; align-items: flex-start; }
  .video input { margin-top: 2px; }
  .bad { margin-bottom: 10px; }
  .danger { color: var(--danger); }
  .between { gap: 12px; flex-wrap: wrap; }
  @media (max-width: 420px) { .modes .btn { padding-inline: 5px; font-size: 13px; } }
</style>
