<script>
	import { api, count, dateTime } from '$lib/api.js';
	import { hub } from '$lib/state.svelte.js';

	hub.crumbs = [{ label: 'Transactions' }];
	const load = api('transactions');
</script>

<div class="content">
	{#await load}
		<p class="muted">Loading…</p>
	{:then data}
		<div class="balance"><span class="muted">Balance</span><h2>{count(data.balance)} Robux</h2></div>
		<div class="table-wrap">
			<table>
				<thead><tr><th>Description</th><th>Date</th><th>Amount</th></tr></thead>
				<tbody>
					{#each data.transactions as t (t.id)}
						<tr><td>{t.description || t.kind}</td><td>{dateTime(t.createdAt)}</td><td>{t.amount > 0 ? '+' : ''}{count(t.amount)}</td></tr>
					{/each}
				</tbody>
			</table>
		</div>
		{#if !data.transactions.length}<div class="empty"><p class="muted">No transactions yet.</p></div>{/if}
	{:catch e}
		<p class="error">{e.message}</p>
	{/await}
</div>

<style>
	.balance { background: var(--surface-1); border-radius: 8px; padding: 16px 20px; margin-bottom: 24px; }
</style>
