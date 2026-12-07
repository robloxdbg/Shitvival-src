<script>
	import { base } from '$app/paths';
	let { what = 'This page' } = $props();
	let missing = $state(false);
</script>

<div class="empty">
	{#if !missing}<img src="{base}/cat.gif" alt="A cat" onerror={() => (missing = true)} />{/if}
	<h3>{what} isn't available yet</h3>
	<a class="btn light large" href="{base}/">Return to Home</a>
</div>

<style>
	img { width: min(360px, 100%); border-radius: 12px; }
</style>
