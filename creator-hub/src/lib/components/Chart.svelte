<script>
	let { labels, values } = $props();
	let top = $derived(Math.max(1, ...values));
</script>

<div class="bars" role="img" aria-label="Daily values: {values.join(', ')}">
	{#each values as v, i (i)}
		<div class="bar" title="{labels[i]}: {v}"><span style="height:{(v / top) * 100}%"></span></div>
	{/each}
</div>
<div class="axis"><span>{labels[0]}</span><span>{labels.at(-1)}</span></div>

<style>
	.bars { display: flex; align-items: flex-end; gap: 4px; height: 180px; border-bottom: 1px solid var(--line-2); }
	.bar { flex: 1; height: 100%; display: flex; align-items: flex-end; }
	.bar span { width: 100%; background: var(--accent); border-radius: 3px 3px 0 0; }
	.axis { display: flex; justify-content: space-between; color: var(--text-3); font-size: 12px; margin-top: 6px; }
</style>
