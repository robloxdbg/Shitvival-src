/** Shared by the shell and its pages. */
export const hub = $state({
	/** undefined while asking, null when signed out */
	user: undefined,
	/** top bar: [{label, href?}] — one entry is the page title, more are a breadcrumb */
	crumbs: [],
	creating: false,
	/** bumped when an experience is created, so lists reload */
	version: 0
});
