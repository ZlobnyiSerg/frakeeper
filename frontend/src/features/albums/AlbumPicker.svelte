<script lang="ts">
  import { onMount } from 'svelte'
  import { Album as AlbumIcon, LoaderCircle, Plus } from '@lucide/svelte'
  import type { Album } from '../../lib/api/contracts'
  import { failure, shots } from '../../lib/format'
  import { getWorkspace } from '../../lib/workspace.svelte'
  import Modal from '../../lib/components/Modal.svelte'
  import { append, membership } from './membership'

  let { ids, onclose }: { ids: number[]; onclose: (saved: boolean) => void } = $props()
  const model = getWorkspace()
  let albums = $state.raw<Album[]>([])
  let chosen = $state(0)
  let name = $state('')
  let loading = $state(true)
  let issue = $state('')
  let saving = $state(false)

  onMount(() => {
    model.client.albums().then(list => {
      albums = list
      chosen = list[0]?.id ?? 0
    }).catch(error => issue = failure(error)).finally(() => loading = false)
  })

  async function add(event: SubmitEvent) {
    event.preventDefault()
    if (saving || loading || (!chosen && !name.trim())) return
    saving = true
    issue = ''
    try {
      const current = chosen ? await model.client.album(chosen) : await model.client.createAlbum(name.trim())
      if (!chosen) {
        // If saving the membership fails, retry against this same album.
        chosen = current.album.id
        albums = [current.album, ...albums]
      }
      const edit = append(membership(current), ids)
      const changes = edit.items.length - current.items.length
      if (changes) await model.client.updateAlbum(current.album.id, edit)
      model.notify(changes ? `В альбом добавлено · ${shots(changes)}` : 'Выбранные кадры уже в альбоме',
        '#albums/' + current.album.id, 'Открыть')
      onclose(true)
    } catch (reason) { issue = failure(reason) }
    finally { saving = false }
  }
</script>

<Modal title="Добавить в альбом" onclose={() => onclose(false)} blockClose={saving}>
  {#if loading}
    <p class="loading" role="status"><LoaderCircle class="spin" size={16}/>Загружаем альбомы…</p>
  {:else}
    <form class="stack" onsubmit={add}>
      {#if albums.length}
        <label class="field">Альбом
          <select bind:value={chosen} disabled={saving}>
            {#each albums as album (album.id)}<option value={album.id}>{album.name} · {shots(album.count)}</option>{/each}
            <option value={0}>Создать новый альбом</option>
          </select>
        </label>
      {/if}
      {#if !chosen}
        <label class="field">Название нового альбома
          <input required maxlength="100" placeholder="Например, «Декабрь»" bind:value={name} disabled={saving}/>
        </label>
      {/if}
      <p class="quiet">{shots(ids.length)} · Оригиналы останутся на месте.</p>
      {#if issue}<p role="alert" class="bad">{issue}</p>{/if}
      <button class="btn primary" type="submit" disabled={saving || (!chosen && !name.trim())}>
        {#if saving}<LoaderCircle class="spin" size={17}/>{:else if !chosen}<Plus size={17}/>{:else}<AlbumIcon size={17}/>{/if}
        {chosen ? 'Добавить' : 'Создать и добавить'}
      </button>
    </form>
  {/if}
</Modal>
