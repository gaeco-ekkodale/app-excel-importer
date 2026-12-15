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
import { describe as group, test } from 'node:test'
import type { BatchReport, ImportCheck, ImportResult, ImportSource } from '../../api/importApi'
import {
	answered,
	batchShare,
	describe,
	importButton,
	inputOf,
	KEPT,
	linesText,
	mappingOf,
	outcomeText,
	sentText,
	targetOf,
	type BatchContext,
	type BatchFile,
	type CheckState,
} from './batch.ts'

let keys = 0
const dropped = (name: string, more: Partial<BatchFile> = {}): BatchFile => ({
	key: `k${++keys}`,
	file: new File(['x'], name),
	kind: name.endsWith('.xlsx') ? 'spreadsheet' : 'mapping',
	...more,
})

const source = (id: string, fileName: string, more: Partial<ImportSource> = {}): ImportSource => ({
	id,
	useCaseId: 'uc',
	fileName,
	mappingFileName: 'Portfolio.mapping',
	createdAt: '2026-11-01T10:00:00Z',
	updatedAt: '2026-11-01T10:00:00Z',
	hasMapping: true,
	...more,
})

const result = (more: Partial<ImportCheck> = {}): ImportCheck => ({
	processedRowCount: 400,
	importedRowCount: 400,
	mappings: [
		{
			sourceClassification: 'Building',
			classificationIdentifier: 'https://ibpdi.org/Building',
			identifierColumn: 'Building ID',
			columnCount: 12,
			columnsFound: 12,
			instanceCount: 120,
			rowsWithoutIdentifier: 0,
		},
	],
	issues: [],
	addedCount: 120,
	updatedCount: 0,
	removedCount: 0,
	relationCount: 80,
	removed: [],
	relationsAddedCount: 80,
	relationsRemovedCount: 0,
	sheets: ['Data'],
	sheet: 'Data',
	mappingFileName: 'Portfolio.mapping',
	unchangedCount: 0,
	...more,
})

/** The check of a line as done, for the input describe asks it with. */
const done = (
	files: BatchFile[],
	context: BatchContext,
	key: string,
	check: ImportCheck,
): CheckState => {
	const line = describe(files, {}, context).find(other => other.file.key === key)
	assert.ok(line?.input, `line ${key} can be checked`)
	return { input: line.input, status: 'done', check }
}

const portfolio = source('s1', 'Portfolio.xlsx')
const context: BatchContext = { sources: [portfolio], loaded: true }

group('where a spreadsheet goes', () => {
	test('a file named like a spreadsheet of the use case updates it, ignoring case', () => {
		assert.deepEqual(targetOf(dropped('portfolio.XLSX'), [portfolio]), {
			source: portfolio,
			by: 'file name',
		})
	})
	test('Change wins over the name, and null makes it new', () => {
		const other = source('s2', 'Energy.xlsx')
		assert.equal(
			targetOf(dropped('Portfolio.xlsx', { chosen: 's2' }), [portfolio, other])?.source.id,
			's2',
		)
		assert.equal(targetOf(dropped('Portfolio.xlsx', { chosen: null }), [portfolio]), undefined)
	})
	test('Update names the spreadsheet whatever the file is called', () => {
		assert.equal(
			targetOf(dropped('Portfolio_v2.xlsx', { replacing: 's1' }), [portfolio])?.by,
			'update',
		)
	})
})

group('the mapping a spreadsheet is read with', () => {
	const map = (name: string, n: number) => ({ file: dropped(name), n })
	test('the one named like the spreadsheet, of several', () => {
		const mappings = [map('Energy.mapping', 3), map('Assets.mapping', 4)]
		const chosen = mappingOf(dropped('Assets.xlsx'), mappings)
		assert.equal(chosen?.kind === 'file' && chosen.n, 4)
	})
	test('the only one of the batch for a new spreadsheet', () => {
		const chosen = mappingOf(dropped('Assets.xlsx'), [map('Energy.mapping', 2)])
		assert.equal(chosen?.kind === 'file' && chosen.by, 'only one')
	})
	test('none of several unrelated ones: the spreadsheet waits for a choice', () => {
		assert.equal(
			mappingOf(dropped('Assets.xlsx'), [map('A.mapping', 2), map('B.mapping', 3)]),
			undefined,
		)
	})
	test('an update keeps its mapping unless one of the same name is dropped', () => {
		const target = { source: portfolio, by: 'file name' as const }
		assert.equal(
			mappingOf(dropped('Portfolio.xlsx'), [map('Other.mapping', 2)], target)?.kind,
			'kept',
		)
		const renewed = mappingOf(
			dropped('Portfolio_2.xlsx'),
			[map('Other.mapping', 2), map('portfolio.mapping', 3)],
			target,
		)
		assert.equal(renewed?.kind === 'file' && renewed.by, 'kept name')
	})
	test('the kept one stays chosen when picked over a dropped one', () => {
		const target = { source: portfolio, by: 'file name' as const }
		assert.equal(
			mappingOf(dropped('Portfolio.xlsx', { mapping: KEPT }), [map('Portfolio.mapping', 2)], target)
				?.kind,
			'kept',
		)
	})
	test('another mapping or worksheet asks the check again', () => {
		const file = dropped('A.xlsx')
		const first = inputOf(file, undefined, {
			kind: 'file',
			key: 'm1',
			name: 'a',
			n: 2,
			by: 'only one',
		})
		assert.notEqual(
			first,
			inputOf(file, undefined, { kind: 'file', key: 'm2', name: 'b', n: 3, by: 'only one' }),
		)
		assert.notEqual(
			first,
			inputOf({ ...file, sheet: 'Two' }, undefined, {
				kind: 'file',
				key: 'm1',
				name: 'a',
				n: 2,
				by: 'only one',
			}),
		)
	})
})

group('the lines of a batch', () => {
	test('spreadsheets first, then the mappings with the lines that use them', () => {
		const mapping = dropped('Assets.mapping')
		const assets = dropped('Assets.xlsx')
		const lines = describe([mapping, assets], {}, { sources: [], loaded: true })
		assert.deepEqual(
			lines.map(line => [line.n, line.file.file.name]),
			[
				[1, 'Assets.xlsx'],
				[2, 'Assets.mapping'],
			],
		)
		assert.deepEqual(lines[1].usedBy, [1])
		assert.equal(lines[1].what, 'Mapping for line 1')
	})

	test('nothing is checked before the spreadsheets of the use case are read', () => {
		const lines = describe(
			[dropped('A.xlsx'), dropped('A.mapping')],
			{},
			{ sources: [], loaded: false },
		)
		assert.equal(lines[0].state, 'checking')
		assert.equal(lines[0].input, undefined)
	})

	test('three spreadsheets: one new, one updating, one faulty', () => {
		const mapping = dropped('Portfolio.mapping')
		const fresh = dropped('Energy.xlsx', { mapping: mapping.key })
		const update = dropped('Portfolio.xlsx')
		const faulty = dropped('Broken.xlsx', { mapping: mapping.key })
		const files = [fresh, update, faulty, mapping]
		const checks = {
			[fresh.key]: done(files, context, fresh.key, result()),
			[update.key]: done(
				files,
				context,
				update.key,
				result({
					addedCount: 34,
					updatedCount: 362,
					removedCount: 6,
					relationsRemovedCount: 2,
					unchangedCount: 10,
				}),
			),
			[faulty.key]: done(
				files,
				context,
				faulty.key,
				result({
					importedRowCount: 0,
					issues: [
						{
							kind: 'IdentifierColumnMissing',
							sourceClassification: 'Building',
							column: 'Building ID',
							closestColumn: 'BuildingID',
							message: 'x',
						},
					],
				}),
			),
		}
		const lines = describe(files, checks, context)
		const [first, second, third, fourth] = lines

		assert.equal(first.state, 'ready')
		assert.equal(first.what, 'New spreadsheet: 120 instances')
		assert.equal(first.sub, '80 relations · 400 rows · mapping of line 4')

		assert.equal(second.state, 'ready')
		assert.equal(second.what, 'Updates Portfolio.xlsx')
		assert.equal(second.sub, '34 instances new, 362 updated, 6 withdrawn · mapping of line 4')
		assert.deepEqual(second.removes, { instances: 6, relations: 2 })

		assert.equal(third.state, 'left-out')
		assert.equal(third.issues[0].where, 'Class Building')
		assert.match(third.issues[0].what, /closest column is "BuildingID"/)

		assert.deepEqual(fourth.usedBy, [1, 2, 3])

		const button = importButton(lines, false)
		assert.equal(button.label, 'Import 2 spreadsheets')
		assert.equal(button.disabled, true, 'what is withdrawn is confirmed first')
		assert.deepEqual(button.withdrawal, { lines: [2], instances: 6, relations: 2 })
		assert.equal(importButton(lines, true).disabled, false)
	})

	test('keeping what the file no longer has needs no confirmation', () => {
		const update = dropped('Portfolio.xlsx', { keepMissing: true })
		const files = [update]
		const checks = {
			[update.key]: done(
				files,
				context,
				update.key,
				result({ addedCount: 0, updatedCount: 3, removedCount: 6 }),
			),
		}
		const lines = describe(files, checks, context)
		assert.equal(importButton(lines, false).withdrawal, undefined)
		assert.equal(lines[0].sub, '3 instances updated · kept mapping')
	})

	test('an update that changes nothing is sent again in full', () => {
		const update = dropped('Portfolio.xlsx')
		const files = [update]
		const checks = {
			[update.key]: done(
				files,
				context,
				update.key,
				result({ addedCount: 0, relationsAddedCount: 0, unchangedCount: 120 }),
			),
		}
		const [line] = describe(files, checks, context)
		assert.equal(line.state, 'ready')
		assert.match(line.sub, /^Nothing changed since it was last sent; sent again in full/)
		assert.equal(importButton([line], false).disabled, false)
	})

	test('a check of another input counts as not done', () => {
		const mapping = dropped('A.mapping')
		const sheet = dropped('A.xlsx')
		const stale: CheckState = { input: 'old', status: 'done', check: result() }
		const [line] = describe([sheet, mapping], { [sheet.key]: stale }, { sources: [], loaded: true })
		assert.equal(line.state, 'checking')
		assert.equal(importButton([line], false).reason, '1 file is still being checked.')
	})

	test('a spreadsheet without a mapping is left out and says what to do', () => {
		const [line] = describe([dropped('A.xlsx')], {}, { sources: [], loaded: true })
		assert.equal(line.state, 'left-out')
		assert.equal(line.sub, 'Drop its mapping (.mapping) with it')
	})

	test('two files updating one spreadsheet: the later one carries a note', () => {
		const a = dropped('Portfolio.xlsx')
		const b = dropped('Portfolio_v2.xlsx', { chosen: 's1' })
		const files = [a, b]
		const checks = {
			[a.key]: done(files, context, a.key, result({ updatedCount: 1 })),
			[b.key]: done(files, context, b.key, result({ updatedCount: 1 })),
		}
		const lines = describe(files, checks, context)
		assert.equal(lines[0].state, 'ready')
		assert.equal(lines[1].state, 'note')
		assert.match(lines[1].sub, /same spreadsheet as line 1/)
	})

	test('a server that could not check is left out with its reason', () => {
		const mapping = dropped('A.mapping')
		const sheet = dropped('A.xlsx')
		const files = [sheet, mapping]
		const line = describe(files, {}, { sources: [], loaded: true })[0]
		const failed: CheckState = {
			input: line.input ?? '',
			status: 'failed',
			error: 'The server could not be reached.',
		}
		const [described] = describe(files, { [sheet.key]: failed }, { sources: [], loaded: true })
		assert.equal(described.state, 'left-out')
		assert.equal(described.error, 'The server could not be reached.')
	})
})

group('progress and summary', () => {
	test('lines and sizes read naturally', () => {
		assert.equal(linesText([3]), 'line 3')
		assert.equal(linesText([1, 2, 4]), 'lines 1, 2 and 4')
		assert.equal(sentText(5 * 1024 * 1024, 20 * 1024 * 1024), '5 of 20 MB')
	})
	test('the bar counts the spreadsheets done and the share of the one running', () => {
		const share = batchShare(['a', 'b', 'c'], {
			a: { status: 'imported', result: imported() },
			b: { status: 'importing', applied: 50, total: 100 },
			c: { status: 'waiting' },
		})
		assert.equal(share, (1 + (0.2 + 0.4) + 0) / 3)
	})
})

const batch = (more: Partial<BatchReport> = {}): BatchReport => ({
	batchId: 'b1',
	importSourceId: 's1',
	useCaseId: 'uc',
	kind: 'delivery',
	status: 'sent',
	fileName: 'Portfolio.xlsx',
	reasons: [],
	startedAt: '2026-11-05T10:00:00Z',
	closedAt: '2026-11-05T10:00:05Z',
	...more,
})

const imported = (more: Partial<ImportResult> = {}): ImportResult => ({
	importSourceId: 's1',
	fileName: 'Portfolio.xlsx',
	processedRowCount: 400,
	importedRowCount: 388,
	nodeCount: 130,
	relationCount: 90,
	withdrawnNodeCount: 6,
	publishedEventCount: 220,
	removedRelationCount: 0,
	unchangedNodeCount: 30,
	unchangedRelationCount: 10,
	addedNodeCount: 40,
	updatedNodeCount: 60,
	addedRelationCount: 80,
	batch: batch(),
	unresolvedReferences: [],
	...more,
})

group('the answer of the server', () => {
	const line = describe([dropped('Portfolio.xlsx')], {}, context)[0]

	test('sent: what the file did against the last delivery, rows left out as a warning', () => {
		const state = answered(imported())
		assert.ok(state.status === 'imported')
		assert.deepEqual(outcomeText(line, state), {
			text: 'Updated · 100 instances new or changed, 6 withdrawn · sent to the event router · 12 rows left out',
			tone: 'warning',
		})
	})

	test('without rows left out it reads as normal', () => {
		const state = answered(imported({ importedRowCount: 400 }))
		assert.ok(state.status === 'imported')
		assert.equal(outcomeText(line, state).tone, 'normal')
	})

	test('a batch that did not reach the event router fails with its reason', () => {
		assert.deepEqual(
			answered(
				imported({
					batch: batch({ status: 'failed', reasons: ['Sending the batch failed: timeout'] }),
				}),
			),
			{ status: 'failed', error: 'Sending the batch failed: timeout' },
		)
		assert.deepEqual(answered(imported({ batch: batch({ status: 'failed' }) })), {
			status: 'failed',
			error: 'It did not reach the event router; import it again.',
		})
	})

	test('a batch whose outcome is unknown fails with its reason, which says to import it again', () => {
		const reason =
			'It is not known whether this import reached the event router (timeout). Import the file again.'
		assert.deepEqual(
			answered(imported({ batch: batch({ status: 'unknown', reasons: [reason] }) })),
			{
				status: 'failed',
				error: reason,
			},
		)
		assert.deepEqual(answered(imported({ batch: batch({ status: 'unknown' }) })), {
			status: 'failed',
			error: 'It is not known whether it reached the event router; import it again.',
		})
	})
})
