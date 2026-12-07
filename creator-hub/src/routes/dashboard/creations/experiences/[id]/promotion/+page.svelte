<script>
	import { resource } from '$lib/experience.svelte.js';

	const r = resource('social-links', 'Promotion');
	let saved = $state(false);

	async function save(event) {
		event.preventDefault();
		saved = await r.send('social-links', { method: 'PUT', body: { items: r.data.items } });
	}
</script>

<div class="content">
	<h3>Social links</h3>
	<p class="muted">Up to five links shown on the experience page.</p>
	{#if r.error}<p class="error">{r.error}</p>{/if}
	{#if r.data}
		<form onsubmit={save}>
			{#each r.data.items as link, i (i)}
				<div class="row">
					<input aria-label="Title" placeholder="Title" bind:value={link.title} maxlength="50" required />
					<input aria-label="URL" type="url" placeholder="https://" bind:value={link.url} maxlength="200" required />
					<button type="button" class="btn" onclick={() => r.data.items.splice(i, 1)}>Remove</button>
				</div>
			{/each}
			<div class="row">
				{#if r.data.items.length < 5}<button type="button" class="btn" onclick={() => r.data.items.push({ title: '', url: '' })}>Add link</button>{/if}
				<button class="btn primary" disabled={r.busy}>Save</button>
				{#if saved}<span class="muted">Saved.</span>{/if}
			</div>
		</form>
	{/if}
</div>

<style>
	form { display: flex; flex-direction: column; gap: 12px; margin-top: 16px; max-width: 720px; }
	.row { display: flex; gap: 8px; flex-wrap: wrap; align-items: center; }
	input[type='url'] { flex: 1; min-width: 220px; }
</style>
