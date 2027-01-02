<script lang="ts">
  import { onMount } from 'svelte'
  import { Album as AlbumIcon, ArrowLeft, ArrowRight, Images, LoaderCircle, Pencil, Pin, PinOff, Plus, Share2, Trash2, X } from '@lucide/svelte'
  import type { Album, AlbumDetail, AlbumEdit } from '../../lib/api/contracts'
  import { ApiError } from '../../lib/api/client'
  import { failure, shots } from '../../lib/format'
  import { getWorkspace } from '../../lib/workspace.svelte'
  import Preview from '../../lib/components/Preview.svelte'
  import Confirm from '../../lib/components/Confirm.svelte'
  import Modal from '../../lib/components/Modal.svelte'
  import Viewer from '../compare/Viewer.svelte'
  import Tile from '../library/Tile.svelte'
  import Sharing from './Sharing.svelte'
  import { membership, move, pin, remove } from './membership'

  let { albumId }: { albumId?: number } = $props()
  const model = getWorkspace()
  let albums = $state.raw<Album[]>([])
  let detail = $state.raw<AlbumDetail | null>(null)
  let error = $state('')
  let modalError = $state('')
  let loading = $state(true)
  let busy = $state(false)
  let editing = $state(false)
  let name = $state('')
  let deleting = $state(false)
  let sharing = $state(false)
  let opened = $state<number | null>(null)
  let pins = $derived(new Map(detail?.items.map(item => [item.capture.id, item.assetId])))
  let request = 0

  async function load() {
    const n = ++request
    try {
      if (albumId) {
        const response = await model.client.album(albumId)
        if (n === request) detail = response
      } else {
        const response = await model.client.albums()
        if (n === request) albums = response
      }
      if (n === request) error = ''
    } catch (reason) {
      if (n === request) error = failure(reason)
    } finally { if (n === request) loading = false }
  }

  async function save(edit: AlbumEdit) {
    if (!detail || busy) return
    request++
    busy = true
    try {
      detail = await model.client.updateAlbum(detail.album.id, edit)
      error = ''
      editing = false
    } catch (reason) {
      if (reason instanceof ApiError && reason.status === 409) await load()
      if (editing) modalError = failure(reason)
      else model.report(reason)
    } finally { busy = false }
  }

  async function submit(event: SubmitEvent) {
    event.preventDefault()
    if (!name.trim() || busy) return
    if (detail) return save({ ...membership(detail), name: name.trim() })
    busy = true
    try {
      const created = await model.client.createAlbum(name.trim())
      location.hash = 'albums/' + created.album.id
    } catch (reason) { modalError = failure(reason) }
    finally { busy = false }
  }

  function editName() {
    name = detail?.album.name ?? ''
    modalError = ''
    editing = true
  }

  async function erase() {
    deleting = false
    if (!detail || busy) return
    busy = true
    try {
      await model.client.removeAlbum(detail.album.id)
      location.hash = 'albums'
      model.notify('Альбом удалён. Кадры остались в архиве.')
    } catch (reason) { model.report(reason) }
    finally { busy = false }
  }

  function closeViewer(changed: boolean) {
    opened = null
    if (changed) void model.refresh()
    void load()
  }

  onMount(() => {
    void load()
    return model.onRefresh(() => { if (!busy && !editing && !opened && !deleting && !sharing) void load() })
  })
</script>

<div class="view">
  {#if albumId}<a class="link back" href="#albums"><ArrowLeft size={15}/>Все альбомы</a>{/if}
  {#if !albumId}
    <div class="view-head">
      <h1>Альбомы</h1>
      <button class="btn" onclick={editName}><Plus size={17}/>Новый альбом</button>
    </div>
  {/if}
  {#if error}
    <div class="notice bad" role="alert">{error}<button class="link" onclick={load}>Обновить</button></div>
  {:else if loading}
    <p role="status" class="loading"><LoaderCircle class="spin" size={18}/>Открываем альбомы…</p>
  {:else if detail}
    {const album = $derived(detail.album)}
    {const edit = $derived(membership(detail))}
    <div class="view-head">
      <div>
        <h1>{album.name}</h1>
        <p>{shots(detail.items.length)} · {album.shared ? (album.passwordProtected ? 'Ссылка с паролем' : 'Доступ по ссылке') : 'Только вы'}</p>
      </div>
      <div class="actions">
        <button class="btn primary" disabled={busy} onclick={() => sharing = true}><Share2 size={16}/>Поделиться</button>
        <a class="btn" href="#library"><Images size={17}/>К кадрам</a>
        <button class="icon" title="Переименовать" aria-label="Переименовать" disabled={busy} onclick={editName}><Pencil size={16}/></button>
        <button class="icon danger" title="Удалить альбом" aria-label="Удалить альбом" disabled={busy} onclick={() => deleting = true}><Trash2 size={16}/></button>
      </div>
    </div>
    {#if detail.items.length}
      <div class="album-grid">
        {#each detail.items as item, i (item.capture.id)}
          {const id = $derived(item.capture.id)}
          {const cover = $derived(album.coverId === id)}
          {const lockLabel = $derived(item.assetId ? 'Показывать текущую версию' : 'Закрепить эту версию')}
          <section>
            <Tile capture={item.capture} onopen={() => opened = id}/>
            <div class="between controls">
              <div class="row">
                <button class="icon flat small" aria-label={'Переместить раньше · ' + item.capture.name} title="Переместить раньше"
                  disabled={i === 0 || busy} onclick={() => save(move(edit, i, i - 1))}><ArrowLeft size={15}/></button>
                <span class="quiet">{i + 1}</span>
                <button class="icon flat small" aria-label={'Переместить позже · ' + item.capture.name} title="Переместить позже"
                  disabled={i === edit.items.length - 1 || busy} onclick={() => save(move(edit, i, i + 1))}><ArrowRight size={15}/></button>
              </div>
              <div class="row">
                <button class={['icon flat small', item.assetId && 'active']} disabled={busy}
                  title={lockLabel} aria-label={lockLabel + ' · ' + item.capture.name} aria-pressed={!!item.assetId}
                  onclick={() => save(pin(edit, id, item.assetId ? null : item.capture.assetId))}>
                  {#if item.assetId}<PinOff size={15}/>{:else}<Pin size={15}/>{/if}
                </button>
                <button class={['icon flat small', cover && 'active']} disabled={busy || cover}
                  aria-label={(cover ? 'Обложка' : 'Сделать обложкой') + ' · ' + item.capture.name}
                  title={cover ? 'Обложка' : 'Сделать обложкой'} onclick={() => save({ ...edit, coverId: id })}>
                  <AlbumIcon size={16}/>
                </button>
                <button class="icon flat small" disabled={busy}
                  aria-label={'Убрать из альбома · ' + item.capture.name} title="Убрать из альбома"
                  onclick={() => save(remove(edit, id))}><X size={16}/></button>
              </div>
            </div>
            <p class="quiet ellipsis">{item.capture.name}{cover ? ' · Обложка' : ''}{item.assetId ? ' · Версия закреплена' : ''}</p>
          </section>
        {/each}
      </div>
    {:else}
      <div class="empty">
        <Images size={32} class="muted"/>
        <h2>Альбом пока пуст</h2>
        <p class="muted">Отметьте фотографии в архиве и нажмите «В альбом».</p>
        <a href="#library" class="btn primary">Выбрать кадры <ArrowRight size={16}/></a>
      </div>
    {/if}
  {:else if albums.length}
    <div class="albums">
      {#each albums as album (album.id)}
        <a href={'#albums/' + album.id}>
          <div class="cover">
            {#if album.coverAssetId}<Preview assetId={album.coverAssetId}/>{:else}<AlbumIcon size={28}/>{/if}
          </div>
          <h2>{album.name}</h2>
          <p class="muted">{shots(album.count)}{album.shared ? (album.passwordProtected ? ' · С паролем' : ' · По ссылке') : ''}</p>
        </a>
      {/each}
    </div>
  {:else}
    <div class="empty">
      <AlbumIcon size={34} class="muted"/>
      <h2>Соберите первый альбом</h2>
      <p class="muted">Добавляйте кадры из архива без копирования оригиналов.</p>
      <button class="btn primary" onclick={editName}><Plus size={16}/>Создать альбом</button>
    </div>
  {/if}
</div>

{#if sharing && detail}
  <Sharing album={detail.album} onclose={() => { sharing = false; void load() }}/>
{/if}
{#if editing}
  <Modal title={detail ? 'Переименовать альбом' : 'Новый альбом'} onclose={() => editing = false} blockClose={busy}>
    <form class="stack" onsubmit={submit}>
      <label class="field">Название
        <input bind:value={name} disabled={busy} maxlength="100" required placeholder="Например, «Зима в горах»"/>
      </label>
      {#if modalError}<p class="bad" role="alert">{modalError}</p>{/if}
      <button type="submit" class="btn primary" disabled={!name.trim() || busy}>{detail ? 'Сохранить' : 'Создать'}</button>
    </form>
  </Modal>
{/if}
{#if deleting}
  <Confirm title="Удалить альбом?" description="Альбом исчезнет вместе с порядком и обложкой. Все кадры останутся в архиве и других альбомах."
    danger confirm="Удалить альбом" onconfirm={erase} onclose={() => deleting = false}/>
{/if}
{#if detail && opened}
  <Viewer initial={[opened]} ids={detail.items.map(item => item.capture.id)} {pins} onclose={closeViewer}/>
{/if}

<style>
  .back { margin-bottom: 16px; }
  .empty { display: grid; justify-items: center; gap: 12px; text-align: center; padding: 14vh 0; }
  .empty .btn { margin-top: 12px; }
  .albums, .album-grid { display: grid; gap: 26px 18px; grid-template-columns: repeat(auto-fill, minmax(min(240px, 100%), 1fr)); }
  .albums { gap: 36px 20px; }
  .albums a { min-width: 0; }
  .cover { display: grid; place-items: center; width: 100%; aspect-ratio: 1.5; background: var(--raised); border-radius: 12px; overflow: hidden; color: var(--muted); box-shadow: 0 -7px 0 -3px var(--strong), 0 -14px 0 -6px var(--raised); margin-top: 8px; }
  .albums a:hover .cover { outline: 2px solid var(--accent); }
  .albums h2 { font-size: 17px; margin: 15px 0 4px; }
  .albums p { font-size: 12px; }
  section { min-width: 0; }
  .controls { gap: 4px; padding-block: 4px; }
  .controls .row { gap: 3px; }
  .controls button.active { opacity: 1; }
  @media (max-width: 580px) {
    .albums { grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 24px 12px; }
    .albums h2 { font-size: 15px; }
  }
</style>
