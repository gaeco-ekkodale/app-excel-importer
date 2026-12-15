// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import type { ProgressActivity } from '../progress/progressBoard.ts'
import type { ConsumptionProgress } from './useConsumptionProgress'
import type { Streams } from './useImportProgress'

/** The projections of the service, in the order of the snackbar. */
const CONSUMED: { source: string; name: string; done: string }[] = [
	{ source: 'guidelines', name: 'guidelines', done: 'Guidelines read' },
	{ source: 'ontologies', name: 'ontologies', done: 'Ontologies read' },
	{ source: 'accessRights', name: 'access rights', done: 'Access rights read' },
	{ source: 'useCases', name: 'use cases', done: 'Use cases read' },
]

/** True while a stream has something to do or cannot go on. */
export const isBusy = (progress: ConsumptionProgress) =>
	progress.pending > 0 || progress.rereading || progress.retrying

/** A projection of the service taking over events of another module: its applied is a read position, so the snackbar counts from where the catch-up began. */
const consumed = (
	progress: ConsumptionProgress,
	name: string,
	doneTitle: string,
): ProgressActivity => ({
	id: progress.source,
	kind: 'consume',
	title: progress.rereading ? `Reading all ${name} again` : `Reading ${name}`,
	left: progress.pending,
	position: progress.applied,
	doneTitle,
})

/** The graph events of imports going out to the event router: the service counts them, so done of total shows. */
const sent = (progress: ConsumptionProgress, name: string | undefined): ProgressActivity => {
	const total = progress.applied + progress.pending
	const title = name ? `Sending ${name}` : 'Sending an import'
	return {
		id: progress.source,
		kind: 'send',
		title: progress.retrying ? `${title} is stuck` : title,
		detail: progress.retrying
			? 'The broker cannot be reached; the service keeps trying'
			: undefined,
		error: progress.retrying,
		done: progress.applied,
		total,
		doneTitle: name ? `${name} sent` : 'Import sent',
	}
}

/**
 * The lines of the snackbar from what the service reports on its own progress hub: the imports it
 * sends and the projections it reads.
 */
export const importActivities = (
	streams: Streams,
	importName: (id: string) => string | undefined,
): ProgressActivity[] => {
	const activities: ProgressActivity[] = []
	const imports = streams['imports']
	if (imports && isBusy(imports))
		activities.push(sent(imports, imports.subjectId ? importName(imports.subjectId) : undefined))
	for (const { source, name, done } of CONSUMED) {
		const progress = streams[source]
		if (progress && isBusy(progress)) activities.push(consumed(progress, name, done))
	}
	return activities
}
