<script>
	import { dateTime } from '$lib/api.js';
	import { resource } from '$lib/experience.svelte.js';

	const r = resource('activity', 'Activity history');
</script>

<div class="content">
	{#if r.error}<p class="error">{r.error}</p>{/if}
	{#if r.data}
		<div class="table-wrap">
			<table>
				<thead><tr><th>Action</th><th>User</th><th>Date</th></tr></thead>
				<tbody>
					{#each r.data.items as a, i (i)}<tr><td>{a.action}</td><td>{a.user}</td><td>{dateTime(a.at)}</td></tr>{/each}
				</tbody>
			</table>
		</div>
		{#if !r.data.items.length}<div class="empty"><p class="muted">Nothing has been changed from the Creator Hub yet.</p></div>{/if}
	{:else if !r.error}<p class="muted">Loading…</p>{/if}
</div>
