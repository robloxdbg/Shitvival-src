<script>
	import { base } from '$app/paths';
	import { count } from '$lib/api.js';
	import Icon from '$lib/components/Icon.svelte';

	let { project, picture } = $props();
	let href = $derived(`${base}/dashboard/creations/experiences/${project.id}`);
</script>

<a class="card" href="{href}/overview">
	<span class="badge"><Icon name={project.visibility === 'public' ? 'globe' : 'lock'} size={12} /> {project.visibility === 'public' ? 'Public' : 'Private'}</span>
	<div class="title">
		{#if picture}<img src={picture} alt="" />{:else}<span class="ph"></span>{/if}
		<b>{project.name}</b>
	</div>
	<div class="muted">Total visits</div>
	<div class="big">{count(project.visits)}</div>
	{#each ['Daily active users', 'D1 retention', 'Daily revenue', 'Avg. playtime'] as label (label)}
		<div class="line"><span>{label}</span><span>--</span></div>
	{/each}
</a>

<style>
	.card { width: 249px; border: 1px solid var(--line); border-radius: 12px; padding: 16px; display: flex; flex-direction: column; gap: 6px; font-size: 12px; }
	.card:hover { border-color: var(--line-2); background: var(--hover); }
	.title { display: flex; align-items: center; gap: 8px; margin: 8px 0 12px; font-size: 14px; }
	.title b { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
	.title img, .ph { width: 24px; height: 24px; border-radius: 6px; background: var(--surface-2); flex-shrink: 0; }
	.big { font-size: 20px; font-weight: 700; margin-bottom: 6px; }
	.line { display: flex; justify-content: space-between; color: var(--text-2); }
</style>
