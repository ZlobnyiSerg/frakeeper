<script lang="ts">
  import { Copy, FolderSearch, FolderSymlink } from '@lucide/svelte'
  import type { ImportMode } from '../../lib/api/contracts'
  import { modeName } from '../../lib/format'

  interface Props {
    mode: ImportMode
    allowMove: boolean
    copyToS3?: boolean
    onchange: (mode: ImportMode) => void
  }
  let { mode, allowMove, copyToS3, onchange }: Props = $props()
  const choices = [
    { mode: 'Copy', icon: Copy, text: 'Сохранить в архиве и оставить на источнике.' },
    { mode: 'Index', icon: FolderSearch, text: 'Открывать оригиналы прямо с источника.' },
    { mode: 'Move', icon: FolderSymlink, text: 'После проверки копий удалить входящие файлы.' }
  ] as const
</script>

<fieldset>
  <legend>Режим импорта</legend>
  {#each choices.filter(c => c.mode !== 'Move' || allowMove) as choice (choice.mode)}
    <label class={{ chosen: mode === choice.mode }}>
      <choice.icon size={19} />
      <span><strong>{modeName[choice.mode]}</strong>
        {choice.mode === 'Copy' && copyToS3 ? 'Сохранить оригиналы в S3 и оставить на источнике.' : choice.text}
      </span>
      <input type="radio" name="mode" value={choice.mode} checked={mode === choice.mode}
        onchange={() => onchange(choice.mode)} />
    </label>
  {/each}
</fieldset>

<style>
  fieldset { display: grid; gap: 9px; }
  legend { margin-bottom: 12px; font-size: 15px; font-weight: 720; }
  label { display: flex; padding: 14px; align-items: center; gap: 12px; border: 1px solid var(--stroke); border-radius: 10px; cursor: pointer; color: var(--muted); }
  label:hover { background: #ffffff06; border-color: var(--strong); }
  label.chosen { border-color: #b7dc7473; background: var(--accent-wash); }
  label.chosen :global(svg) { color: var(--accent); }
  span { display: grid; gap: 3px; flex: 1; font-size: 12px; line-height: 1.5; }
  strong { color: var(--text); font-size: 13px; }
</style>
