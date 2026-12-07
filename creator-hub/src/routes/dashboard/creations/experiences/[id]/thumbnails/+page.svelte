<script>
	import { page } from '$app/state';
	import { api } from '$lib/api.js';
	import { hub } from '$lib/state.svelte.js';

	// The experience's thumbnails: uploaded images and YouTube videos, shown in this order on the game page.
	let project = $state(null);
	let items = $state([]);
	let max = $state(10);
	let error = $state('');
	let busy = $state(false);
	let playing = $state(null);
	let videoUrl = $state('');
	let videoTitle = $state('');
	let imageTitle = $state('');
	let fileInput = $state(null);

	const base = () => `projects/${project.id}/media`;
	const apply = (list) => {
		items = list.items;
		max = list.max;
	};

	$effect(() => {
		const id = page.params.id;
		project = null;
		error = '';
		Promise.all([api(`projects/${id}`), api(`projects/${id}/media`)])
			.then(([p, list]) => {
				project = p;
				apply(list);
				hub.crumbs = [{ label: 'Creations', href: '/dashboard/creations' }, { label: p.name, href: `/dashboard/creations/experiences/${p.id}/overview` }, { label: 'Thumbnails' }];
			})
			.catch((e) => (error = e.message));
	});

	async function run(action) {
		busy = true;
		error = '';
		try {
			apply(await action());
		} catch (e) {
			error = e.message;
		} finally {
			busy = false;
		}
	}

	function upload(event) {
		event.preventDefault();
		const file = fileInput?.files?.[0];
		if (!file) return (error = 'Choose a PNG or JPEG image.');
		const form = new FormData();
		form.append('file', file);
		form.append('title', imageTitle);
		run(async () => {
			const list = await api(`${base()}/images`, { method: 'POST', body: form });
			fileInput.value = '';
			imageTitle = '';
			return list;
		});
	}

	function addVideo(event) {
		event.preventDefault();
		run(async () => {
			const list = await api(`${base()}/videos`, { method: 'POST', body: { url: videoUrl, title: videoTitle } });
			videoUrl = '';
			videoTitle = '';
			return list;
		});
	}

	function move(index, by) {
		const ids = items.map((m) => m.id);
		const [id] = ids.splice(index, 1);
		ids.splice(index + by, 0, id);
		run(() => api(`${base()}/order`, { method: 'PUT', body: { ids } }));
	}

	function remove(item) {
		if (!confirm(`Remove this ${item.type === 'youtube' ? 'video' : 'image'} from the thumbnails?`)) return;
		run(() => api(`${base()}/${item.id}`, { method: 'DELETE' }));
	}
</script>

<div class="content">
	{#if project}
		<section>
			<h3>Thumbnails</h3>
			<p class="muted">Images and YouTube videos shown on the experience page, in this order. The first one is the experience's thumbnail everywhere else; a video shows its YouTube preview frame there and plays on the experience page. Up to {max}.</p>
		</section>

		{#if items.length}
			<ol class="gallery">
				{#each items as item, i (item.id)}
					<li>
						<div class="frame">
							{#if item.type === 'youtube' && playing === item.id}
								<iframe src={`https://www.youtube-nocookie.com/embed/${item.videoId}?autoplay=1`} title={item.title || 'YouTube video'} allow="autoplay; encrypted-media; picture-in-picture" allowfullscreen></iframe>
							{:else}
								<img src={item.imageUrl} alt={item.title || ''} />
								{#if item.type === 'youtube'}
									<button class="play" title="Play" onclick={() => (playing = item.id)}>▶</button>
								{/if}
							{/if}
							{#if i === 0}<span class="tag">Thumbnail</span>{/if}
						</div>
						<div class="meta">
							<span class="title">{item.title || (item.type === 'youtube' ? 'YouTube video' : 'Image')}</span>
							<span class="muted">{item.type === 'youtube' ? 'YouTube' : 'Image'}</span>
						</div>
						<div class="row">
							<button class="btn" disabled={busy || i === 0} onclick={() => move(i, -1)} title="Move earlier">←</button>
							<button class="btn" disabled={busy || i === items.length - 1} onclick={() => move(i, 1)} title="Move later">→</button>
							<button class="btn danger" disabled={busy} onclick={() => remove(item)}>Remove</button>
						</div>
					</li>
				{/each}
			</ol>
		{:else}
			<p class="muted">No thumbnails yet: the experience shows the default image.</p>
		{/if}

		{#if error}<p class="error">{error}</p>{/if}

		{#if items.length < max}
			<div class="forms">
				<form onsubmit={upload}>
					<h3>Upload an image</h3>
					<p class="muted">PNG or JPEG, up to 5 MB. 16:9 (for example 1920×1080) looks best.</p>
					<input type="file" accept="image/png,image/jpeg" bind:this={fileInput} required />
					<label>Alt text (optional)<input bind:value={imageTitle} maxlength="100" /></label>
					<button class="btn primary large" disabled={busy}>Upload image</button>
				</form>
				<form onsubmit={addVideo}>
					<h3>Add a YouTube video</h3>
					<p class="muted">Paste a YouTube link (youtube.com/watch?v=…, youtu.be/…, or a Shorts link).</p>
					<label>YouTube link<input bind:value={videoUrl} placeholder="https://www.youtube.com/watch?v=…" required /></label>
					<label>Title (optional)<input bind:value={videoTitle} maxlength="100" /></label>
					<button class="btn primary large" disabled={busy}>Add video</button>
				</form>
			</div>
		{/if}
	{:else if error}
		<p class="error">{error}</p>
	{:else}
		<p class="muted">Loading…</p>
	{/if}
</div>

<style>
	section { display: flex; flex-direction: column; gap: 8px; max-width: 760px; margin-bottom: 20px; }
	.gallery { list-style: none; padding: 0; margin: 0 0 24px; display: grid; grid-template-columns: repeat(auto-fill, minmax(260px, 1fr)); gap: 16px; }
	.gallery li { display: flex; flex-direction: column; gap: 8px; background: var(--surface-1); border-radius: 12px; padding: 10px; }
	.frame { position: relative; aspect-ratio: 16 / 9; border-radius: 8px; overflow: hidden; background: var(--surface-2); }
	.frame img, .frame iframe { width: 100%; height: 100%; object-fit: cover; border: 0; display: block; }
	.play { position: absolute; inset: 0; margin: auto; width: 56px; height: 40px; border-radius: 10px; background: #e62117; color: #fff; font-size: 18px; }
	.tag { position: absolute; left: 8px; top: 8px; background: var(--accent); color: #fff; font-size: 12px; font-weight: 700; padding: 2px 8px; border-radius: 6px; }
	.meta { display: flex; justify-content: space-between; gap: 8px; }
	.title { font-weight: 600; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
	.row { display: flex; gap: 6px; }
	.row .danger { margin-left: auto; }
	.forms { display: grid; grid-template-columns: repeat(auto-fit, minmax(300px, 1fr)); gap: 24px; max-width: 900px; }
	form { display: flex; flex-direction: column; gap: 14px; background: var(--surface-1); border-radius: 12px; padding: 16px; }
	form button { align-self: flex-start; }
</style>
