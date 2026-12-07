<script>
	import { resource } from '$lib/experience.svelte.js';
	import Entries from '$lib/components/Entries.svelte';

	const passes = resource('game-passes', 'Monetization');
	const products = resource('developer-products', 'Monetization');
	const badges = resource('badges', 'Monetization');
	let tab = $state('passes');
</script>

<div class="content">
	<div class="pills">
		{#each [['passes', 'Passes'], ['products', 'Developer products'], ['badges', 'Badges']] as [key, label] (key)}
			<button class="pill" class:on={tab === key} onclick={() => (tab = key)}>{label}</button>
		{/each}
	</div>
	<div class="body">
		{#if tab === 'passes'}
			<p class="muted">Passes appear in the experience's store. Buying them isn't available yet.</p>
			<Entries resource={passes} path="game-passes" noun="pass" priced />
		{:else if tab === 'products'}
			<p class="muted">Buying developer products in game isn't available yet.</p>
			<Entries resource={products} path="developer-products" noun="developer product" priced />
		{:else}
			<Entries resource={badges} path="badges" noun="badge" />
		{/if}
	</div>
</div>

<style>
	.body { margin-top: 20px; display: flex; flex-direction: column; gap: 12px; align-items: flex-start; }
	.body :global(.table-wrap) { align-self: stretch; }
</style>
