<script>
	import { api } from '$lib/api.js';

	/** kinds: [[value, label, accepted extensions]] */
	let { kinds, onclose, ondone } = $props();
	let kind = $state(kinds[0][0]);
	let name = $state('');
	let description = $state('');
	let files = $state();
	let error = $state('');
	let busy = $state(false);

	async function submit(event) {
		event.preventDefault();
		busy = true;
		error = '';
		const form = new FormData();
		form.set('kind', kind);
		form.set('name', name);
		form.set('description', description);
		form.set('file', files[0]);
		try {
			await api('uploads', { method: 'POST', body: form });
			ondone();
		} catch (e) {
			error = e.message;
		} finally {
			busy = false;
		}
	}
</script>

<svelte:window onkeydown={(e) => e.key === 'Escape' && onclose()} />

<div class="overlay">
	<form onsubmit={submit}>
		<h2>Upload asset</h2>
		<label>Type<select bind:value={kind}>{#each kinds as [value, label] (value)}<option {value}>{label}</option>{/each}</select></label>
		<label>File<input type="file" accept={kinds.find((k) => k[0] === kind)?.[2]} bind:files required /></label>
		{#if kind === 'Shirt' || kind === 'Pants'}<p class="muted">Use the 585 × 559 clothing template.</p>{/if}
		<label>Name<input bind:value={name} maxlength="50" required /></label>
		<label>Description<textarea bind:value={description} maxlength="1000" rows="3"></textarea></label>
		{#if error}<p class="error">{error}</p>{/if}
		<div class="actions">
			<button type="button" class="btn large" onclick={onclose}>Cancel</button>
			<button class="btn primary large" disabled={busy || !files?.length || !name.trim()}>{busy ? 'Uploading…' : 'Upload'}</button>
		</div>
	</form>
</div>

<style>
	.overlay { position: fixed; inset: 0; background: rgba(0, 0, 0, 0.7); display: grid; place-items: center; z-index: 10; padding: 16px; }
	form { width: min(460px, 100%); max-height: 100%; overflow: auto; background: var(--surface-1); border-radius: 12px; padding: 24px; display: flex; flex-direction: column; gap: 12px; }
	.actions { display: flex; justify-content: flex-end; gap: 8px; }
</style>
