<script>
	import { count } from '$lib/api.js';

	/** A creatable and editable list: badges, game passes, developer products. */
	let { resource: r, path, noun, priced = false } = $props();
	let draft = $state(null);

	const blank = () => ({ id: 0, name: '', description: '', price: 0, forSale: true, enabled: true });
	async function save(event) {
		event.preventDefault();
		const { id, ...body } = draft;
		const ok = await r.send(id ? `${path}/${id}` : path, { method: id ? 'PATCH' : 'POST', body }, path === 'badges');
		if (ok) draft = null;
	}
</script>

<button class="btn primary large" onclick={() => (draft = blank())}>Create {noun}</button>
{#if r.error}<p class="error">{r.error}</p>{/if}
{#if draft}
	<form onsubmit={save}>
		<label>Name<input bind:value={draft.name} maxlength="50" required /></label>
		<label>Description<textarea bind:value={draft.description} maxlength="1000" rows="3"></textarea></label>
		{#if priced}
			<label>Price (Robux)<input type="number" min="0" step="1" bind:value={draft.price} required /></label>
			<label class="check"><input type="checkbox" bind:checked={draft.forSale} /> For sale</label>
		{:else}
			<label class="check"><input type="checkbox" bind:checked={draft.enabled} /> Enabled</label>
		{/if}
		<div class="actions">
			<button class="btn primary" disabled={r.busy}>Save</button>
			<button type="button" class="btn" onclick={() => (draft = null)}>Cancel</button>
		</div>
	</form>
{/if}
{#if r.data}
	<div class="table-wrap">
		<table>
			<thead><tr><th>Name</th><th>ID</th><th>{priced ? 'Price' : 'Awarded'}</th><th>Status</th><th></th></tr></thead>
			<tbody>
				{#each r.data.items as item (item.id)}
					<tr>
						<td>{item.name}</td>
						<td>{item.id}</td>
						<td>{count(priced ? item.price : item.awarded)}</td>
						<td>{priced ? (item.forSale ? 'For sale' : 'Off sale') : item.enabled ? 'Enabled' : 'Disabled'}</td>
						<td><button class="btn" onclick={() => (draft = { ...blank(), ...item })}>Edit</button></td>
					</tr>
				{/each}
			</tbody>
		</table>
	</div>
	{#if !r.data.items.length}<div class="empty"><p class="muted">No {noun} yet.</p></div>{/if}
{/if}

<style>
	form { display: flex; flex-direction: column; gap: 12px; max-width: 520px; border: 1px solid var(--line); border-radius: 12px; padding: 20px; margin: 16px 0; }
	.check { flex-direction: row; align-items: center; }
	.check input { min-height: 0; }
	.actions { display: flex; gap: 8px; }
	.table-wrap { margin-top: 16px; }
</style>
