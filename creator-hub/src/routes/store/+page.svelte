<script>
	import { api, thumbnails, count } from '$lib/api.js';
	import { hub } from '$lib/state.svelte.js';
	import Icon from '$lib/components/Icon.svelte';

	hub.crumbs = [{ label: 'Store' }];
	let keyword = $state('');
	let asked = $state('');
	let rows = $state(null);
	let pictures = $state({});
	let error = $state('');
	let latest = 0;

	async function search(event) {
		event?.preventDefault();
		const mine = ++latest;
		asked = keyword.trim();
		rows = null;
		error = '';
		const find = async (extra) => (await api(`/_h/catalog/v2/search/items/details?${new URLSearchParams({ keyword: asked, limit: '30', ...extra })}`)).data;
		try {
			const found = asked
				? [[`Results for “${asked}”`, await find({})]]
				: [['Trending', await find({ sortType: '2' })], ['Shop New', await find({ sortType: '3' })]];
			const t = await thumbnails('assets', [...new Set(found.flatMap(([, items]) => items.map((i) => i.id)))].slice(0, 100));
			if (mine !== latest) return;
			pictures = t;
			rows = found;
		} catch (e) {
			error = e.message;
		}
	}
	search();
</script>

<div class="content">
	<form onsubmit={search}>
		<div class="search"><Icon name="regular-magnifying-glass" size={18} /><input type="search" placeholder="Search" aria-label="Search the store" maxlength="50" bind:value={keyword} /></div>
	</form>
	{#if error}
		<p class="error">{error}</p>
	{:else if !rows}
		<p class="muted">Loading…</p>
	{:else}
		{#each rows as [title, items] (title)}
			<h3>{title}</h3>
			<div class="row" class:wrap={asked}>
				{#each items as item (item.id)}
					<a class="tile" href="/catalog/{item.id}" data-sveltekit-reload>
						{#if pictures[item.id]}<img class="tile-img" src={pictures[item.id]} alt="" />{:else}<span class="tile-img"></span>{/if}
						<span>{item.price ? `${count(item.price)} Robux` : item.price === 0 ? 'FREE' : 'Off sale'}</span>
						<span>{item.name}</span>
					</a>
				{/each}
			</div>
			{#if !items.length}<p class="muted">No items found.</p>{/if}
		{/each}
	{/if}
</div>

<style>
	form { display: flex; justify-content: flex-end; }
	.search { display: flex; align-items: center; gap: 8px; width: min(384px, 100%); border: 1px solid var(--line-2); border-radius: 999px; padding: 0 14px; }
	.search input { flex: 1; border: 0; outline: 0; padding-left: 0; }
	h3 { margin: 32px 0 20px; }
	.row { display: grid; grid-auto-flow: column; grid-auto-columns: 174px; gap: 24px; overflow-x: auto; padding-bottom: 8px; }
	.row.wrap { grid-auto-flow: row; grid-template-columns: repeat(auto-fill, 174px); }
</style>
