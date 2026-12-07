<script>
	import { dateTime } from '$lib/api.js';
	import { resource } from '$lib/experience.svelte.js';

	const r = resource('servers', 'Monitoring');
	$effect(() => {
		const timer = setInterval(() => r.reload++, 10000);
		return () => clearInterval(timer);
	});
</script>

<div class="content">
	<h3>Servers</h3>
	<p class="muted">Updated every 10 seconds.</p>
	{#if r.error}<p class="error">{r.error}</p>{/if}
	{#if r.data}
		<div class="table-wrap">
			<table>
				<thead><tr><th>Job ID</th><th>Status</th><th>Players</th><th>Port</th><th>Started</th><th></th></tr></thead>
				<tbody>
					{#each r.data.items as s (s.jobId)}
						<tr>
							<td><code>{s.jobId}</code></td>
							<td>{s.ready ? 'Running' : 'Starting'}</td>
							<td title={s.players.map((p) => p.name).join(', ')}>{s.players.length} / {s.maxPlayers}{s.players.length ? ` (${s.players.map((p) => p.name).join(', ')})` : ''}</td>
							<td>{s.port}</td>
							<td>{dateTime(s.started)}</td>
							<td><button class="btn danger" disabled={r.busy} onclick={() => confirm('Shut this server down? Its players are disconnected.') && r.send(`servers/${s.jobId}/shutdown`, { method: 'POST' })}>Shut down</button></td>
						</tr>
					{/each}
				</tbody>
			</table>
		</div>
		{#if !r.data.items.length}<div class="empty"><p class="muted">No server is running.</p></div>{/if}
	{:else if !r.error}<p class="muted">Loading…</p>{/if}
</div>
