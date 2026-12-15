// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import assert from 'node:assert/strict'
import { test } from 'node:test'
import { importActivities } from './progressActivities.ts'
import type { ConsumptionProgress } from './useConsumptionProgress'

const stream = (
	source: string,
	values: Partial<ConsumptionProgress> = {},
): ConsumptionProgress => ({
	source,
	pending: 0,
	applied: 0,
	subjectId: null,
	retrying: false,
	rereading: false,
	...values,
})

test('the access rights hand what is left and their read position to the board, which counts from there', () => {
	const [line] = importActivities(
		{ accessRights: stream('accessRights', { pending: 3, applied: 812 }) },
		() => undefined,
	)

	assert.equal(line.id, 'accessRights')
	assert.equal(line.kind, 'consume')
	assert.equal(line.title, 'Reading access rights')
	assert.equal(line.left, 3)
	assert.equal(line.position, 812)
	assert.equal(line.doneTitle, 'Access rights read')
	assert.equal(line.total, undefined)
})

test('the access rights read again show as rereading, and not at all once caught up', () => {
	const rereading = importActivities(
		{ accessRights: stream('accessRights', { rereading: true }) },
		() => undefined,
	)
	assert.equal(rereading[0].title, 'Reading all access rights again')
	assert.equal(rereading[0].detail, undefined)

	assert.deepEqual(
		importActivities({ accessRights: stream('accessRights', { applied: 812 }) }, () => undefined),
		[],
	)
})

test('the projections come in the order of the snackbar, after the import', () => {
	const busy = { pending: 1 }
	const lines = importActivities(
		{
			useCases: stream('useCases', busy),
			accessRights: stream('accessRights', busy),
			imports: stream('imports', busy),
			guidelines: stream('guidelines', busy),
			ontologies: stream('ontologies', busy),
		},
		() => undefined,
	)

	assert.deepEqual(
		lines.map(line => line.id),
		['imports', 'guidelines', 'ontologies', 'accessRights', 'useCases'],
	)
})
