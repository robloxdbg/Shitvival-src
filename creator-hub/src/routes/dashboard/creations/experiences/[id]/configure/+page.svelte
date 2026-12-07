<script>
	import { page } from '$app/state';
	import { base } from '$app/paths';
	import { goto } from '$app/navigation';
	import { api } from '$lib/api.js';
	import { hub } from '$lib/state.svelte.js';

	let project = $state(null);
	let genres = $state([]);
	let error = $state('');
	let saved = $state(false);
	let busy = $state(false);

	$effect(() => {
		const id = page.params.id;
		project = null;
		error = '';
		Promise.all([api(`projects/${id}`), api('projects')])
			.then(([p, all]) => {
				project = p;
				genres = all.genres;
				hub.crumbs = [{ label: 'Creations', href: '/dashboard/creations' }, { label: p.name, href: `/dashboard/creations/experiences/${p.id}/overview` }, { label: 'Configurations' }];
			})
			.catch((e) => (error = e.message));
	});

	async function run(action) {
		busy = true;
		error = '';
		saved = false;
		try {
			await action();
		} catch (e) {
			error = e.message;
		} finally {
			busy = false;
		}
	}
	function save(event) {
		event.preventDefault();
		const { name, description, visibility, maxPlayers, genre } = project;
		run(async () => {
			project = await api(`projects/${project.id}`, { method: 'PATCH', body: { name, description, visibility, maxPlayers, genre } });
			hub.version++; // the name beside the page changes too
			saved = true;
		});
	}
	function remove() {
		if (!confirm(`Delete “${project.name}”? Its votes, badges and play history go with it. This cannot be undone.`)) return;
		run(async () => {
			await api(`projects/${project.id}`, { method: 'DELETE' });
			goto(`${base}/dashboard/creations`);
		});
	}
</script>

<div class="content">
	{#if project}
		<form onsubmit={save}>
			<label>Name<input bind:value={project.name} maxlength="50" required /></label>
			<label>Description<textarea bind:value={project.description} maxlength="1000" rows="5"></textarea></label>
			<label>Game access
				<select bind:value={project.visibility}>
					<option value="private">Private</option>
					<option value="public">Public</option>
				</select>
			</label>
			<label>Max players<input type="number" min="1" max="700" bind:value={project.maxPlayers} required /></label>
			<label>Genre
				<select bind:value={project.genre}>
					<option value={null}>None</option>
					{#each genres as g (g)}<option value={g}>{g}</option>{/each}
				</select>
			</label>
			<p class="muted">Place ID {project.placeId}. {project.playable ? 'A server starts when someone joins.' : 'Publish a place so players can join.'}</p>
			{#if error}<p class="error">{error}</p>{/if}
			{#if saved}<p class="muted">Saved.</p>{/if}
			<div class="actions">
				<button class="btn primary large" disabled={busy}>Save Changes</button>
				<button type="button" class="btn danger large" disabled={busy} onclick={remove}>Delete</button>
			</div>
		</form>
	{:else if error}
		<p class="error">{error}</p>
	{:else}
		<p class="muted">Loading…</p>
	{/if}
</div>

<style>
	form { display: flex; flex-direction: column; gap: 20px; max-width: 640px; }
	.actions { display: flex; gap: 8px; flex-wrap: wrap; }
</style>
