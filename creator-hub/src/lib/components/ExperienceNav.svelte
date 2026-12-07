<script>
	import { base } from '$app/paths';
	import { api, thumbnails } from '$lib/api.js';
	import { experience } from '$lib/nav.js';
	import { hub } from '$lib/state.svelte.js';

	let { id, path } = $props();
	let project = $state(null);
	let picture = $state('');
	$effect(() => {
		hub.version;
		project = null;
		picture = '';
		api(`projects/${id}`).then((p) => (project = p)).catch(() => {});
		thumbnails('games', [id]).then((t) => (picture = t[id] ?? ''));
	});
</script>

<aside>
	<div class="head">
		{#if picture}<img src={picture} alt="" />{:else}<span></span>{/if}
		<b>{project?.name ?? ''}</b>
	</div>
	{#each experience as [label, slug] (slug)}
		{@const href = `/dashboard/creations/experiences/${id}/${slug}`}
		<a class:on={path === href} href="{base}{href}">{label}</a>
	{/each}
</aside>

<style>
	aside { width: 216px; flex-shrink: 0; height: 100vh; position: sticky; top: 0; border-right: 1px solid var(--line); padding: 0 12px 16px; overflow-y: auto; }
	.head { display: flex; align-items: center; gap: 10px; height: 69px; border-bottom: 1px solid var(--line); margin-bottom: 16px; }
	.head img, .head span { width: 32px; height: 32px; border-radius: 6px; background: var(--surface-2); flex-shrink: 0; }
	.head b { font-weight: 600; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
	a { display: flex; align-items: center; height: 40px; margin-bottom: 4px; padding: 0 12px; border-radius: 8px; font-weight: 600; color: var(--text-1); }
	a:hover, a.on { background: var(--hover); }
	@media (max-width: 900px) {
		aside { width: 100%; height: auto; position: static; border-right: 0; border-bottom: 1px solid var(--line); display: flex; flex-wrap: wrap; gap: 4px; }
		.head { width: 100%; margin: 0; }
	}
</style>
