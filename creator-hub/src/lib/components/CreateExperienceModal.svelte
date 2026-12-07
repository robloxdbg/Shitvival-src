<script>
	import { api } from '$lib/api.js';

	let { onclose, oncreated } = $props();
	let name = $state('');
	let description = $state('');
	let visibility = $state('private');
	let error = $state('');
	let busy = $state(false);

	async function submit(event) {
		event.preventDefault();
		busy = true;
		error = '';
		try {
			oncreated(await api('projects', { method: 'POST', body: { name, description, visibility } }));
		} catch (e) {
			error = e.message;
		} finally {
			busy = false;
		}
	}
</script>

<svelte:window onkeydown={(e) => e.key === 'Escape' && onclose()} />

<div class="overlay">
	<form class="modal" onsubmit={submit}>
		<h2>Create experience</h2>
		<label>Name<input bind:value={name} maxlength="50" required /></label>
		<label>Description<textarea bind:value={description} maxlength="1000" rows="3"></textarea></label>
		<label>
			Visibility
			<select bind:value={visibility}>
				<option value="private">Private</option>
				<option value="public">Public</option>
			</select>
		</label>
		<p class="muted">This adds the experience's page. Publish a place under Publish settings so players can join.</p>
		{#if error}<p class="error">{error}</p>{/if}
		<div class="actions">
			<button type="button" class="btn large" onclick={onclose}>Cancel</button>
			<button class="btn primary large" disabled={busy || !name.trim()}>Create</button>
		</div>
	</form>
</div>

<style>
	.overlay {
		position: fixed;
		inset: 0;
		background: rgba(0, 0, 0, 0.7);
		display: grid;
		place-items: center;
		z-index: 10;
		padding: 16px;
	}
	.modal {
		width: min(440px, 100%);
		background: var(--surface-1);
		border-radius: 12px;
		padding: 24px;
		display: flex;
		flex-direction: column;
		gap: 12px;
	}
	.modal h2 {
		margin: 0;
	}
	.actions {
		display: flex;
		justify-content: flex-end;
		gap: 8px;
	}
</style>
