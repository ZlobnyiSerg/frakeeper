<script lang="ts">
  import Modal from './Modal.svelte'

  interface Props {
    title: string
    description: string
    confirm: string
    onconfirm: () => void
    onclose: () => void
    danger?: boolean
  }
  let { title, description, confirm, onconfirm, onclose, danger = false }: Props = $props()
</script>

<Modal {title} {onclose}>
  <p class="muted">{description}</p>
  <div class="actions">
    <button class="btn flat" onclick={onclose}>Отмена</button>
    <button class={['btn', danger ? 'danger' : 'primary']} onclick={onconfirm}>{confirm}</button>
  </div>
</Modal>

<style>
  .actions { margin-top: 24px; justify-content: flex-end; }
</style>
