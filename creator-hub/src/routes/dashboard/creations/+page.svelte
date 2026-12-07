<script>
	import { base } from '$app/paths';
	import { api, thumbnails } from '$lib/api.js';
	import { hub } from '$lib/state.svelte.js';
	import Icon from '$lib/components/Icon.svelte';
	import Toggle from '$lib/components/Toggle.svelte';

	hub.crumbs = [{ label: 'Experiences' }];
	let onlyPublic = $state(false);
	let sort = $state('updatedAt');
	let ascending = $state(false);
	let search = $state('');
	let tab = $state('mine');
	let pictures = $state({});
	const load = api('projects').then((r) => {
		thumbnails('games', r.projects.map((p) => p.id)).then((t) => (pictures = t));
		return r.projects;
	});
	const arrange = (projects) =>
		projects
			.filter((p) => (!onlyPublic || p.visibility === 'public') && p.name.toLowerCase().includes(search.trim().toLowerCase()))
			.sort((a, b) => String(a[sort]).localeCompare(String(b[sort])) * (ascending ? 1 : -1));
</script>

<div class="content">
	<div class="pills">
		<button class="pill" class:on={tab === 'mine'} onclick={() => (tab = 'mine')}>My Experiences</button>
		<button class="pill" class:on={tab === 'shared'} onclick={() => (tab = 'shared')}>Shared With Me</button>
	</div>
	<div class="filters">
		<span class="show">Show:</span>
		<Toggle bind:checked={onlyPublic} label="Public" />
		<select bind:value={sort} aria-label="Sort by">
			<option value="updatedAt">Sort by: Last Updated Date</option>
			<option value="createdAt">Sort by: Created Date</option>
			<option value="name">Sort by: Name</option>
		</select>
		<button class="direction" class:up={ascending} aria-label="Reverse order" onclick={() => (ascending = !ascending)}><Icon name="regular-arrow-small-down" /></button>
		<input type="search" placeholder="Search" aria-label="Search experiences" bind:value={search} />
	</div>
	<button class="btn primary hero" onclick={() => (hub.creating = true)}>Create Experience <Icon name="regular-arrow-up-right-from-square" /></button>

	{#if tab === 'shared'}
		<div class="empty"><p class="muted">Nothing has been shared with you.</p></div>
	{:else}
		{#await load}
			<p class="muted">Loading…</p>
		{:then projects}
			{@const shown = arrange(projects)}
			<div class="grid">
				{#each shown as p (p.id)}
					<a class="tile" href="{base}/dashboard/creations/experiences/{p.id}/overview">
						{#if pictures[p.id]}<img class="tile-img" src={pictures[p.id]} alt="" />{:else}<span class="tile-img"></span>{/if}
						<span class="badge"><Icon name={p.visibility === 'public' ? 'globe' : 'lock'} size={12} /> {p.visibility === 'public' ? 'Public' : 'Private'}</span>
						<span class="tile-name">{p.name}</span>
					</a>
				{/each}
			</div>
			{#if !shown.length}<div class="empty"><p class="muted">No experiences to show.</p></div>{/if}
		{:catch e}
			<p class="error">{e.message}</p>
		{/await}
	{/if}
</div>

<style>
	.filters { display: flex; align-items: center; gap: 16px; flex-wrap: wrap; margin: 16px 0; }
	.show { font-size: 16px; margin-left: 12px; }
	.direction { width: 32px; height: 32px; display: grid; place-items: center; }
	.direction.up { transform: rotate(180deg); }
	.hero { margin-bottom: 24px; }
</style>
