<script lang="ts">
  import {
    ArrowUpRight, Check, ChevronRight, Columns2, Crown, Eye, File, FileDown, Layers2,
    Link2, LoaderCircle, Plus, ScanLine, Split, Star, Undo2, X
  } from '@lucide/svelte'
  import type { CaptureDetail } from '../../lib/api/contracts'
  import { originalUrl } from '../../lib/api/client'
  import {
    bytes, capturedAt, duration, groupName, kindName, label, number,
    replicaName, shots, shutter, verdictName, verdicts
  } from '../../lib/format'
  import Preview from '../../lib/components/Preview.svelte'
  import Confirm from '../../lib/components/Confirm.svelte'
  import type { ViewerModel } from './viewer-model.svelte'

  interface Props {
    viewer: ViewerModel
    detail: CaptureDetail
    onopen: (id: number) => void
    oncompare: (id: number) => void
  }
  let { viewer, detail, onopen, oncompare }: Props = $props()
  let capture = $derived(detail.capture)
  let current = $derived(detail.assets.find(a => a.id === capture.assetId))
  let tab = $state('Выбор')
  let tagText = $state('')
  let confirmSplit = $state(false)

  async function addTag(event: SubmitEvent) {
    event.preventDefault()
    const value = tagText.trim()
    if (!value || viewer.saving || capture.tags.includes(value)) return
    if (await viewer.decide({ tags: [...capture.tags, value] })) tagText = ''
  }
</script>

<div class="details">
  <div class="intro">
    <strong class="name wrap">{capture.name}</strong>
    <p class="quiet">{capturedAt(capture.captured, capture.offset)}</p>
    <div class="between">
      <div class="stars" role="group" aria-label="Рейтинг">
        {#each [1,2,3,4,5] as value (value)}
          <button aria-pressed={capture.stars === value} aria-label={'Оценка ' + value} title={'Оценка ' + value}
            class={{ rated: value <= capture.stars }} disabled={viewer.saving}
            onclick={() => viewer.decide({ stars: value === capture.stars ? 0 : value })}>
            <Star size={18} fill={value <= capture.stars ? 'currentColor' : 'none'}/>
          </button>
        {/each}
      </div>
      <button class="btn small flat" title="Отменить последнее ручное изменение" onclick={() => viewer.undo()}
        disabled={!detail.canUndo || viewer.saving}><Undo2 size={15}/>Отменить</button>
    </div>
  </div>
  <div class="tabs" role="group" aria-label="Сведения о кадре">
    {#each ['Выбор','Файлы','Данные'] as section (section)}
      <button aria-pressed={tab === section} onclick={() => tab = section}>{section}</button>
    {/each}
  </div>

  <fieldset class="content" disabled={viewer.saving}>
    {#if tab === 'Выбор'}
      <section>
        <div class="between">
          <h3>Статус</h3>
          {#if capture.manual}
            <button class="link" onclick={() => viewer.decide({ verdict: 'Auto' })}>Вернуть авто</button>
          {:else}
            <span class="quiet">Автоматически</span>
          {/if}
        </div>
        <div class="actions verdict">
          {#each verdicts as verdict (verdict)}
            <button class={['btn small', verdict === capture.verdict && 'active']}
              aria-pressed={verdict === capture.verdict} onclick={() => viewer.decide({ verdict })}>
              {verdictName[verdict]}
            </button>
          {/each}
        </div>
      </section>

      {#if capture.groupId}
        {const groupId = $derived(capture.groupId)}
        <section class="group">
          <div class="between">
            <h3 class="row"><Layers2 size={17}/>{capture.groupKind ? groupName[capture.groupKind] : 'Серия'}</h3>
            <span class="quiet">{shots(capture.groupSize)}</span>
          </div>
          <div class="members">
            {#each detail.members as member (member.id)}
              <button class={{ chosen: member.id === capture.id }} title={member.name}
                aria-label={'Открыть в серии ' + member.name} aria-pressed={member.id === capture.id} onclick={() => onopen(member.id)}>
                <Preview assetId={member.assetId} ready={member.hasPreview}/>
                {#if member.leader}<span><Crown size={13}/></span>{/if}
              </button>
            {/each}
          </div>
          <div class="actions">
            {#if capture.leader}
              <span class="row accent"><Crown size={15}/>Главный кадр</span>
            {:else}
              <button class="btn small" onclick={() => viewer.decide({ makeLeader: true })}><Crown size={15}/>Сделать главным</button>
            {/if}
            <button class="btn small flat" onclick={() => confirmSplit = true}><Split size={15}/>Разделить</button>
          </div>
          {#if confirmSplit}
            <Confirm title="Разделить серию?" description="Все кадры серии станут самостоятельными. Оригиналы останутся на месте."
              confirm="Разделить" onclose={() => confirmSplit = false} onconfirm={() => { confirmSplit = false; void viewer.split(groupId) }}/>
          {/if}
        </section>
      {/if}

      <section>
        <div class="between">
          <h3>Техническая оценка</h3>
          {#if capture.score !== null}<strong class="accent">{Math.round(capture.score)} / 100</strong>{/if}
        </div>
        {#if detail.sharpness !== null}
          <div class="between metric"><span>Резкость</span><b>{number(detail.sharpness)} / 100</b></div>
          <progress aria-label="Резкость" max="100" value={detail.sharpness}></progress>
        {/if}
        {#if detail.clipping !== null}
          <div class="between metric"><span>Потеря деталей</span><b>{number(detail.clipping)}%</b></div>
        {/if}
        {#if detail.reasons.length}
          <ul>{#each detail.reasons as reason (reason)}<li>{label(reason)}</li>{/each}</ul>
        {:else if capture.score === null}
          <p class="quiet">Оценка недоступна.</p>
        {/if}
        {#if !capture.video}
          <button class="link analysis" onclick={() => viewer.analyze()}><ScanLine size={15}/>Повторить анализ</button>
        {/if}
      </section>

      <section>
        <h3>Метки</h3>
        {#if capture.tags.length}
          <div class="actions tags">
            {#each capture.tags as tag (tag)}
              <button class="pill wrap" title={'Убрать метку «' + tag + '»'} aria-label={'Убрать метку «' + tag + '»'}
                onclick={() => viewer.decide({ tags: capture.tags.filter(t => t !== tag) })}>{tag}<X size={12}/></button>
            {/each}
          </div>
        {/if}
        <form class="row" onsubmit={addTag}>
          <input type="text" aria-label="Новая метка" placeholder="Новая метка" bind:value={tagText} maxlength="40"/>
          <button class="icon" aria-label="Добавить метку" title="Добавить метку" type="submit"
            disabled={!tagText.trim() || capture.tags.includes(tagText.trim())}><Plus size={17}/></button>
        </form>
      </section>
      {#if detail.variants.length}
        <button class="btn variants" onclick={() => tab = 'Файлы'}><Link2 size={16}/>Варианты · {detail.variants.length}<ChevronRight size={15}/></button>
      {/if}
    {:else if tab === 'Файлы'}
      <section>
        <h3>Исходники</h3>
        {#each detail.assets as asset (asset.id)}
          <div class="file">
            <div class="between">
              <strong class="wrap">{asset.name}</strong>
              {#if asset.available}
                <a class="icon flat small" download={asset.name} title="Скачать оригинал" aria-label={'Скачать ' + asset.name}
                  href={originalUrl(asset.id)}><FileDown size={16}/></a>
              {/if}
            </div>
            <p class="quiet">{kindName[asset.kind]} · {bytes(asset.bytes)} · {asset.managed ? (asset.sourceId === 's3' ? 'В S3' : 'В архиве') : 'На источнике'}</p>
            <code>{asset.path}</code>
            {#if !asset.available || asset.issue}
              <p class="warn">{label(asset.issue, 'Файл недоступен')}</p>
            {/if}
            {#if asset.managed && asset.replica !== 'None'}
              <p class={asset.replica === 'Verified' ? 'accent' : 'warn'}>{replicaName[asset.replica]}</p>
            {/if}
            {#if asset.kind !== 'Xmp' && asset.kind !== 'Video'}
              <div class="actions">
                <button class={['btn small', asset.primary && 'active']} disabled={asset.primary || !asset.available}
                  onclick={() => viewer.decide({ primaryAssetId: asset.id })}><File size={13}/>{asset.primary ? 'Основной' : 'В основные'}</button>
                <button class={['btn small', capture.assetId === asset.id && 'active']}
                  disabled={capture.assetId === asset.id || !asset.available || !asset.hasPreview}
                  onclick={() => viewer.decide({ displayAssetId: asset.id })}><Eye size={14}/>{capture.assetId === asset.id ? 'Для показа' : 'Показывать'}</button>
              </div>
            {/if}
          </div>
        {/each}
      </section>
      {#if detail.variants.length}
        <section>
          <h3>Варианты</h3>
          {#each detail.variants as variant (variant.id)}
            {const other = $derived(variant.other)}
            <div class="file">
              <button class="related" onclick={() => onopen(other.id)}>
                <span><Preview assetId={other.assetId} ready={other.hasPreview}/></span>
                <strong class="wrap">{other.name}</strong>
                <ArrowUpRight size={15}/>
              </button>
              <p class="quiet">{variant.state === 'Confirmed' ? 'Связь подтверждена' : 'Похожий кадр'}</p>
              <div class="actions">
                <button class="btn small" onclick={() => oncompare(other.id)}><Columns2 size={14}/>Сравнить</button>
                {#if variant.state === 'Suggested'}
                  <button class="btn small" onclick={() => viewer.relation(variant.id, true)}><Check size={14}/>Связать</button>
                {:else}
                  <button class={['btn small', capture.assetId === other.assetId && 'active']} disabled={!other.hasPreview || capture.assetId === other.assetId}
                    onclick={() => viewer.decide({ displayAssetId: other.assetId })}><Eye size={14}/>{capture.assetId === other.assetId ? 'Для показа' : 'Показывать'}</button>
                {/if}
                <button class="btn small flat" onclick={() => viewer.relation(variant.id, false)}>
                  {variant.state === 'Suggested' ? 'Отклонить связь' : 'Разъединить'}
                </button>
              </div>
            </div>
          {/each}
        </section>
      {/if}
    {:else}
      <section>
        <h3>Съёмка</h3>
        <dl>
          <dt>Камера</dt><dd>{capture.camera ?? '—'}</dd>
          <dt>Объектив</dt><dd>{capture.lens ?? '—'}</dd>
          <dt>Фокусное</dt><dd>{capture.focalLength ? number(capture.focalLength) + ' мм' : '—'}</dd>
          <dt>Диафрагма</dt><dd>{detail.aperture ? 'ƒ/' + number(detail.aperture) : '—'}</dd>
          <dt>Выдержка</dt><dd>{detail.shutter ? shutter(detail.shutter) : '—'}</dd>
          <dt>ISO</dt><dd>{detail.iso ?? '—'}</dd>
          <dt>Источник даты</dt><dd>{label(detail.dateSource, 'Неизвестен')}</dd>
          {#if current?.width && current?.height}
            <dt>Размер</dt><dd>{current.width} × {current.height}</dd>
          {/if}
          {#if current?.codec}<dt>Кодек</dt><dd>{current.codec}</dd>{/if}
          {#if current?.duration}<dt>Длительность</dt><dd>{duration(current.duration)}</dd>{/if}
        </dl>
      </section>
      <section>
        <h3>Источники</h3>
        <ul>{#each detail.sources as source (source)}<li class="wrap">{source}</li>{/each}</ul>
        <button class="link" onclick={() => tab = 'Файлы'}>Все файлы <ChevronRight size={15}/></button>
      </section>
    {/if}
  </fieldset>
  {#if viewer.saving}<span class="saving" role="status"><LoaderCircle class="spin" size={16}/>Сохранение…</span>{/if}
</div>

<style>
  .details { font-size: 13px; }
  .intro, section { padding: 18px 20px; }
  .intro { padding-bottom: 10px; }
  .intro .between { margin: 11px -6px 0; gap: 5px; }
  .name { font-size: 15px; }
  .intro p { margin-top: 5px; }
  .stars { display: flex; }
  .stars button { color: #909aa6; width: 28px; height: 32px; }
  .stars button.rated, .stars button:hover { color: #ffda83; }
  .tabs { display: flex; justify-content: space-evenly; padding-inline: 8px; border-bottom: 1px solid var(--stroke); }
  .tabs button { flex: 1; position: relative; font-size: 12px; color: var(--muted); font-weight: 700; padding-block: 12px; }
  .tabs button[aria-pressed=true] { color: var(--accent); }
  .tabs button[aria-pressed=true]::after { content: ''; position: absolute; bottom: -1px; inset-inline: 10px; background: var(--accent); height: 2px; }
  section + section { border-top: 1px solid var(--stroke); }
  h3 { font-size: 14px; }
  .actions { margin-top: 12px; gap: 6px; }
  .actions .btn { font-size: 11px; }
  .actions .btn.active { opacity: 1; }
  .link { font-size: 12px; }
  .metric { color: var(--muted); margin-top: 10px; font-size: 12px; }
  .metric b { color: var(--text); }
  ul { padding-left: 18px; margin: 13px 0 6px; font-size: 12px; color: var(--muted); }
  li + li { margin-top: 5px; }
  .analysis { margin-top: 12px; }
  .members { display: flex; margin-top: 12px; gap: 6px; padding: 2px 2px 6px; overflow-x: auto; scrollbar-width: thin; }
  .members button { width: 75px; height: 58px; position: relative; overflow: hidden; border-radius: 6px; flex: none; }
  .members button:focus-visible { outline-offset: -2px; }
  .members .chosen { outline: 2px solid var(--accent); outline-offset: -2px; }
  .members span { position: absolute; top: 4px; right: 4px; border-radius: 4px; color: var(--accent); padding: 2px 4px; background: #000a; }
  .group .actions { justify-content: space-between; font-size: 12px; }
  .tags .pill { max-width: 100%; padding: 7px 10px; }
  .tags .pill:hover { background: var(--hover); }
  form { margin-top: 10px; }
  form input { flex: 1; font-size: 12px; }
  .variants { margin: 0 20px 20px; }
  .file { margin-top: 15px; }
  .file + .file { padding-top: 12px; border-top: 1px solid var(--stroke); }
  .file p { font-size: 12px; margin-top: 5px; }
  code { display: block; color: var(--muted); font-size: 11px; margin-top: 6px; }
  .related { display: flex; gap: 9px; align-items: center; text-align: left; }
  .related span { display: block; width: 50px; height: 38px; border-radius: 5px; overflow: hidden; flex: none; }
  .related:hover { color: var(--accent); }
  dl { display: grid; grid-template-columns: auto minmax(0,1fr); gap: 10px 20px; margin-top: 12px; font-size: 12px; }
  dt { color: var(--muted); }
  dd { text-align: right; overflow-wrap: anywhere; }
  .saving { display: flex; align-items: center; gap: 10px; padding: 4px 20px; color: var(--muted); }
  .content :global(.quiet) { margin-top: 5px; }
</style>
