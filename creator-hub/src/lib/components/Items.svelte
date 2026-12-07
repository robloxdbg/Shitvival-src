<script>
	import { api, thumbnails, count } from '$lib/api.js';
	import Icon from '$lib/components/Icon.svelte';
	import UploadModal from '$lib/components/UploadModal.svelte';
	import { hub } from '$lib/state.svelte.js';
	import { art } from '$lib/media.js';

	/** groups: [[pill label, [asset kind names] or null for all]]; empty: heading for the empty state */
	let { groups, empty, uploads } = $props();
	let uploading = $state(false);
	let error = $state('');

	async function sell(item) {
		const answer = prompt(item.forSale ? `“${item.name}” is on sale. Enter a new price in Robux, or leave empty to take it off sale.` : `Price in Robux to put “${item.name}” on sale:`, item.price ?? '');
		if (answer === null) return;
		error = '';
		try {
			await api(`assets/${item.id}`, { method: 'PATCH', body: answer.trim() === '' ? { forSale: false } : { forSale: true, price: Math.round(Number(answer)) } });
			hub.version++;
		} catch (e) {
			error = e.message;
		}
	}
	let picked = $state(0);
	let pictures = $state({});
	const load = api('assets').then((r) => {
		thumbnails('assets', r.assets.slice(0, 100).map((a) => a.id)).then((t) => (pictures = t));
		return r.assets;
	});
	const inGroup = (assets, kinds) => {
		const all = groups.flatMap(([, k]) => k ?? []);
		return assets.filter((a) => (kinds ?? all).includes(a.kind));
	};
</script>

<div class="content">
	<div class="pills">
		{#each groups as [label], i (label)}
			<button class="pill" class:on={picked === i} onclick={() => (picked = i)}>{label}</button>
		{/each}
	</div>
	<div class="pad">
		<button class="btn primary hero" onclick={() => (uploading = true)}>Upload asset</button>
		{#if error}<p class="error">{error}</p>{/if}
	</div>
	{#await load}
		<p class="muted pad">Loading…</p>
	{:then assets}
		{@const shown = inGroup(assets, groups[picked][1])}
		{#if shown.length}
			<div class="grid pad">
				{#each shown as a (a.id)}
					<div class="tile">
						<a href="/catalog/{a.id}" data-sveltekit-reload>
							{#if pictures[a.id]}<img class="tile-img" src={pictures[a.id]} alt="" />{:else}<span class="tile-img"></span>{/if}
						</a>
						<span class="tile-name">{a.name}</span>
						<span class="muted">{a.kind} · {a.forSale ? `${count(a.price)} Robux` : 'Off sale'}</span>
						<button class="btn" onclick={() => sell(a)}>{a.forSale ? 'Change price' : 'Sell'}</button>
					</div>
				{/each}
			</div>
		{:else}
			<div class="empty">
				<img src={art.avatarSetup} alt="" width="160" />
				<h3>{empty}</h3>
				<p class="muted">Nothing here yet. Upload your first one.</p>
			</div>
		{/if}
	{:catch e}
		<p class="error pad">{e.message}</p>
	{/await}
</div>

{#if uploading}
	<UploadModal kinds={uploads} onclose={() => (uploading = false)} ondone={() => ((uploading = false), hub.version++)} />
{/if}

<style>
	.pad { margin-top: 24px; }
	</style>
