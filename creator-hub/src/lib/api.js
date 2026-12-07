import { base } from '$app/paths';

let csrf = '';

/** Calls the platform. Writes retry once with the token a 403 answers with, like the rest of the site. */
export async function api(path, { method = 'GET', body } = {}) {
	const url = path.startsWith('/_h/') ? path : `${base}/api/${path}`;
	const form = body instanceof FormData;
	const send = () =>
		fetch(url, {
			method,
			credentials: 'same-origin',
			headers: {
				...(body && !form ? { 'content-type': 'application/json' } : {}),
				...(csrf ? { 'x-csrf-token': csrf } : {})
			},
			body: !body || form ? body : JSON.stringify(body)
		});
	let res = await send();
	if (res.status === 403 && res.headers.get('x-csrf-token')) {
		csrf = res.headers.get('x-csrf-token') ?? '';
		res = await send();
	}
	const data = await res.json().catch(() => null);
	if (!res.ok) throw new Error(data?.errors?.[0]?.message ?? `Request failed (${res.status})`);
	return data;
}

const kinds = {
	games: (ids) => `games/icons?universeIds=${ids}&size=512x512`,
	assets: (ids) => `assets?assetIds=${ids}&size=420x420`,
	users: (ids) => `users/avatar-headshot?userIds=${ids}&size=150x150`
};

/** Thumbnail URLs by id: kind is 'games' (experience icons), 'assets' (catalog items) or 'users' (headshots). */
export async function thumbnails(kind, ids) {
	if (!ids.length) return {};
	try {
		const { data } = await api(`/_h/thumbnails/v1/${kinds[kind](ids.join(','))}&format=Png`);
		return Object.fromEntries(data.filter((t) => t.imageUrl).map((t) => [t.targetId, t.imageUrl]));
	} catch {
		return {}; // pictures are optional: the cards fall back to a placeholder
	}
}

export const count = (n) => Number(n ?? 0).toLocaleString('en-US');
export const date = (s) => new Date(s).toLocaleDateString('en-US');
export const dateTime = (s) => new Date(s).toLocaleString('en-US');
