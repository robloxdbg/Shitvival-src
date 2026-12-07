<script>
	import { base } from '$app/paths';
	import { page } from '$app/state';
	import { hub } from '$lib/state.svelte.js';
	hub.crumbs = [];
</script>

<div class="empty">
	<h2>{page.status === 404 ? '404 Page Not Found' : 'Something went wrong'}</h2>
	<p class="muted">We couldn't find the page you were looking for</p>
	<a class="btn light large" href="{base}/">Return to Home</a>
</div>
