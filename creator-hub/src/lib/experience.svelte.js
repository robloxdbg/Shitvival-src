import { page } from '$app/state';
import { api } from '$lib/api.js';
import { hub } from '$lib/state.svelte.js';

/**
 * Loads one resource of the experience in the address and sets the breadcrumb. Returns an object with
 * data, error, busy, and send(path, options) which replaces data with the answer when it has one.
 */
export function resource(name, title) {
	const state = $state({ data: null, error: '', busy: false, reload: 0 });
	const base = () => `experiences/${page.params.id}`;
	$effect(() => {
		const id = page.params.id;
		state.reload;
		state.error = '';
		api(`projects/${id}`)
			.then((p) => (hub.crumbs = [{ label: 'Creations', href: '/dashboard/creations' }, { label: p.name, href: `/dashboard/creations/experiences/${id}/overview` }, { label: title }]))
			.catch(() => {});
		api(`${base()}/${name}`)
			.then((d) => (state.data = d))
			.catch((e) => (state.error = e.message));
	});
	state.send = async (path, options, replace = true) => {
		state.busy = true;
		state.error = '';
		try {
			const answer = await api(`${base()}/${path}`, options);
			if (replace) state.data = answer;
			else state.reload++;
			return true;
		} catch (e) {
			state.error = e.message;
			return false;
		} finally {
			state.busy = false;
		}
	};
	return state;
}
