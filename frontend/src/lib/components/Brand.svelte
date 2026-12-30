<script lang="ts">
  let { size = 34 }: { size?: number } = $props()
</script>

<span class="brand" style:--mark-size={size + 'px'}>
  <img src="/mark.svg" width={size} height={size} alt="" />Frakeeper
</span>

<style>
  .brand { display: inline-flex; align-items: center; gap: 10px; color: var(--text); font-weight: 780; font-size: calc(var(--mark-size) * .63); letter-spacing: -.05em; }
</style>
