/**
 * Builds a static single-page app: the site's API server hands out the files at /creator-hub and answers
 * /creator-hub/api itself (CreatorHubController.cs).
 * @returns {import('@sveltejs/kit').Adapter}
 */
function singlePage(out = 'build') {
	return {
		name: 'single-page',
		async adapt(builder) {
			builder.rimraf(out);
			builder.writeClient(`${out}`);
			await builder.generateFallback(`${out}/index.html`);
		}
	};
}

/** @type {import('@sveltejs/kit').Config} */
const config = {
	kit: {
		adapter: singlePage(),
		paths: { base: '/creator-hub', relative: false }
	}
};

export default config;
