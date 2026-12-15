// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

// What the dropped files do, as one batch: plain functions without React or requests, so that
// `npm test` runs them in Node. Imports from elsewhere are types only, or carry their extension.

import type { CheckIssue, ImportCheck, ImportResult, ImportSource } from '../../api/importApi'
import { classLabel, counted, formatSize, stem, type FileKind } from './files.ts'

/** The mapping kept with a spreadsheet from its last import, as a choice. */
export const KEPT = 'kept'

/** A dropped or chosen file of the batch. */
export interface BatchFile {
	key: string
	file: File
	kind: FileKind
	/** The spreadsheet the file was chosen for with Update. */
	replacing?: string
	/** What Change chose: the spreadsheet it updates, or null for a new one. */
	chosen?: string | null
	/** The mapping chosen for a spreadsheet: the key of a mapping of the batch, or KEPT. */
	mapping?: string
	/** The worksheet chosen; without one the server reads the one of last time, else the first. */
	sheet?: string
	/** For an update, keeps what the file no longer has instead of withdrawing it. */
	keepMissing?: boolean
}

/** Where the check of a spreadsheet stands, for the input it was asked with. */
export type CheckState = { input: string } & (
	| { status: 'sending'; sent: number; total: number }
	| { status: 'checking' }
	| { status: 'failed'; error: string }
	| { status: 'done'; check: ImportCheck }
)

/** Before importing a file is checked, ready (perhaps with a note) or left out. */
export type LineState = 'checking' | 'ready' | 'note' | 'left-out'

/** The spreadsheet a file updates, and how that was told. */
export interface Target {
	source: ImportSource
	by: 'update' | 'file name' | 'choice'
}

/** The mapping a spreadsheet is read with: one of the batch, or the one kept from last time. */
export type MappingChoice =
	| {
			kind: 'file'
			key: string
			name: string
			n: number
			by: 'choice' | 'name' | 'kept name' | 'only one'
	  }
	| { kind: 'kept'; name: string }

/** A reason a file cannot be imported in full: where, what, and what to do. */
export interface Issue {
	where: string
	what: string
	fix: string
}

/** One line of the batch: a file and what importing it would do. */
export interface BatchLine {
	file: BatchFile
	/** The position, from 1: the spreadsheets first, then the mappings. */
	n: number
	state: LineState
	/** What happens, in a few words. */
	what: string
	/** The detail below it. */
	sub: string
	tone: 'normal' | 'warning' | 'error'
	/** The share sent for the check, while it is sent. */
	sent?: number
	target?: Target
	mapping?: MappingChoice
	/** What the check of a spreadsheet is asked; undefined while it cannot be checked. */
	input?: string
	check?: ImportCheck
	/** A check the server could not do; Try again checks once more. */
	error?: string
	/** Why a line is left out, in a few words. */
	reason?: string
	issues: Issue[]
	/** For a mapping, the lines of the spreadsheets read with it. */
	usedBy: number[]
	/** For an update, what it withdraws from the use case. */
	removes: { instances: number; relations: number }
}

/** What the batch is held against: the spreadsheets of the use case. */
export interface BatchContext {
	sources: ImportSource[]
	/** Whether they are loaded; until then nothing is checked. */
	loaded: boolean
}

/** "line 3", "lines 1 and 2", "lines 1, 2 and 4". */
export const linesText = (lines: number[]) => {
	if (lines.length === 1) return `line ${lines[0]}`
	return `lines ${lines.slice(0, -1).join(', ')} and ${lines[lines.length - 1]}`
}

/** How much of a file is sent, in the unit of its size: "18 of 31 MB". */
export const sentText = (sent: number, total: number) => {
	const size = formatSize(total)
	const unit = size.split(' ')[1]
	const factor = { B: 1, KB: 1024, MB: 1024 ** 2, GB: 1024 ** 3 }[unit] ?? 1
	const value = sent / factor
	return `${value.toLocaleString(undefined, { maximumFractionDigits: value < 10 ? 1 : 0 })} of ${size}`
}

/** The spreadsheets first, then the mappings, each in the order they came. */
export const ordered = <T extends { kind: FileKind }>(files: T[]) => [
	...files.filter(file => file.kind === 'spreadsheet'),
	...files.filter(file => file.kind === 'mapping'),
]

const sameName = (a: string, b: string) => a.trim().toLowerCase() === b.trim().toLowerCase()

/**
 * The spreadsheet a file updates: the one Change or Update chose, else the one of the same file
 * name; none for a new one. Names are compared ignoring case: the client compares names, the
 * server decides identity by ID.
 */
export const targetOf = (file: BatchFile, sources: ImportSource[]): Target | undefined => {
	if (file.chosen !== undefined) {
		const chosen = sources.find(source => source.id === file.chosen)
		return chosen && { source: chosen, by: 'choice' }
	}
	const replacing = file.replacing
		? sources.find(source => source.id === file.replacing)
		: undefined
	if (replacing) return { source: replacing, by: 'update' }
	const named = sources.find(source => sameName(source.fileName, file.file.name))
	return named && { source: named, by: 'file name' }
}

/**
 * The mapping a spreadsheet is read with: the one chosen, else the mapping of the batch named
 * like it, else for an update the one kept from last time - unless a mapping of that name was
 * dropped - else the only mapping of the batch; none when that leaves several or none.
 */
export const mappingOf = (
	file: BatchFile,
	mappings: { file: BatchFile; n: number }[],
	target?: Target,
): MappingChoice | undefined => {
	const kept: MappingChoice | undefined = target?.source.hasMapping
		? { kind: 'kept', name: target.source.mappingFileName || 'the mapping of last time' }
		: undefined
	const of = (
		entry: { file: BatchFile; n: number } | undefined,
		by: Extract<MappingChoice, { kind: 'file' }>['by'],
	) =>
		entry &&
		({ kind: 'file', key: entry.file.key, name: entry.file.file.name, n: entry.n, by } as const)

	if (file.mapping === KEPT && kept) return kept
	const chosen = of(
		mappings.find(entry => entry.file.key === file.mapping),
		'choice',
	)
	if (chosen) return chosen
	const named = of(
		mappings.find(entry => sameName(stem(entry.file.file.name), stem(file.file.name))),
		'name',
	)
	if (named) return named
	if (kept && target) {
		const renewed = of(
			mappings.find(entry => sameName(entry.file.file.name, target.source.mappingFileName)),
			'kept name',
		)
		return renewed ?? kept
	}
	return mappings.length === 1 ? of(mappings[0], 'only one') : undefined
}

/** What the check of a spreadsheet depends on; a check asked with another input is stale. */
export const inputOf = (file: BatchFile, target: Target | undefined, mapping: MappingChoice) =>
	[
		file.key,
		mapping.kind === 'kept' ? KEPT : mapping.key,
		target?.source.id ?? 'new',
		file.sheet ?? '',
	].join('|')

/** Issues that leave a whole class out, rather than one of its columns. */
const WHOLE_CLASS = new Set([
	'ClassificationNotFound',
	'NoPropertyResolved',
	'NoIdentifierColumn',
	'IdentifierColumnMissing',
	'NoWriteRightOnClassification',
])

/** An issue in the words of the user; the server's sentence stays available as its message. */
export const issueText = (issue: CheckIssue) => {
	const closest = issue.closestColumn ? ` The closest column is "${issue.closestColumn}".` : ''
	switch (issue.kind) {
		case 'ColumnMissing':
			return `Column "${issue.column}" is not in the sheet; this property is left as it is.${closest}`
		case 'PropertyNotFound':
			return `Column "${issue.column}": its property is not in this class of the guideline, so it is not imported.`
		case 'PropertyNotAssigned':
			return `Column "${issue.column}": its property has nowhere to store values, so it is not imported.`
		case 'IdentifierColumnMissing':
			return `The ID column "${issue.column}" is not in the sheet, so nothing of this class is imported.${closest}`
		case 'ClassificationNotFound':
			return 'The class is not in the guideline version the mapping names, so nothing of it is imported.'
		case 'NoWriteRight':
			return `Column "${issue.column}": you may not write its property in this use case, so it is not imported.`
		case 'NoWriteRightOnClassification':
			return 'You may not write any property of this class in this use case, so nothing of it is imported.'
		case 'NoPropertyResolved':
			return 'None of its properties are in the guideline, so nothing of it is imported.'
		case 'NoIdentifierColumn':
			return 'The mapping names no ID column, so nothing of it is imported.'
		default:
			return issue.message
	}
}

const FIX: Record<string, string> = {
	ColumnMissing: 'Name the column alike in the sheet and the mapping.',
	PropertyNotFound: 'Name a property of the class in the mapping.',
	PropertyNotAssigned: 'Name a property the class stores values in.',
	IdentifierColumnMissing: 'Add the ID column to the sheet, or name the right one in the mapping.',
	ClassificationNotFound: 'Name a class of the guideline version in the mapping.',
	NoWriteRight: 'Leave the column out, or get the right to write it in this use case.',
	NoWriteRightOnClassification: 'Get the right to write the class in this use case.',
	NoPropertyResolved: 'Name properties of the class in the mapping.',
	NoIdentifierColumn: 'Name the ID column in the mapping.',
	RelationDirectionUnclear: 'Give each part one whole in the sheet, e.g. each storey one building.',
}

/** The class an issue is about, by the name the mapping gives it. */
const classOf = (check: ImportCheck, source: string) => {
	const mapping = check.mappings.find(entry => entry.sourceClassification === source)
	return mapping ? classLabel(mapping.classificationIdentifier) : source
}

/** The issues of a check, each with where it is and what to do. */
export const issuesOf = (check: ImportCheck): Issue[] =>
	check.issues.map(issue => ({
		where: `Class ${classOf(check, issue.sourceClassification)}`,
		what: issueText(issue),
		fix: FIX[issue.kind] ?? 'Correct the mapping or the sheet and drop them again.',
	}))

/** How a class of the mapping fares in the sheet. */
export interface ClassFinding {
	state: 'ok' | 'check' | 'skipped'
	name: string
	/** The name the mapping gives it, when it reads differently. */
	source?: string
	instances?: number
	identifierColumn?: string
	columnsFound?: number
	columnCount?: number
	rowsWithoutIdentifier: number
	issues: CheckIssue[]
}

/** What the mapping finds in the sheet, one entry per class. */
export const findingsOf = (check: ImportCheck): ClassFinding[] => {
	const bySource = new Map<string, CheckIssue[]>()
	check.issues.forEach(issue =>
		bySource.set(issue.sourceClassification, [
			...(bySource.get(issue.sourceClassification) ?? []),
			issue,
		]),
	)
	const found = check.mappings.map((mapping): ClassFinding => {
		const issues = bySource.get(mapping.sourceClassification) ?? []
		const whole = issues.some(issue => WHOLE_CLASS.has(issue.kind)) || mapping.instanceCount === 0
		const name = classLabel(mapping.classificationIdentifier)
		return {
			state: whole
				? 'skipped'
				: issues.length > 0 || mapping.rowsWithoutIdentifier > 0
					? 'check'
					: 'ok',
			name,
			source: mapping.sourceClassification !== name ? mapping.sourceClassification : undefined,
			instances: mapping.instanceCount,
			identifierColumn: mapping.identifierColumn,
			columnsFound: mapping.columnsFound,
			columnCount: mapping.columnCount,
			rowsWithoutIdentifier: mapping.rowsWithoutIdentifier,
			issues,
		}
	})
	const mapped = new Set(check.mappings.map(mapping => mapping.sourceClassification))
	const skipped = [...bySource.keys()]
		.filter(source => !mapped.has(source))
		.map((source): ClassFinding => ({
			state: 'skipped',
			name: source,
			rowsWithoutIdentifier: 0,
			issues: bySource.get(source) ?? [],
		}))
	return [...found, ...skipped]
}

/** Whether importing would change anything: an instance or relation to add, update or withdraw. */
export const changesAnything = (check: ImportCheck, keepMissing: boolean) =>
	check.addedCount + check.updatedCount + check.relationsAddedCount > 0 ||
	(!keepMissing && check.removedCount + check.relationsRemovedCount > 0)

/** "34 new, 362 updated, 6 withdrawn"; what an update changes. */
export const changesText = (check: ImportCheck, keepMissing: boolean) => {
	const parts = (
		[
			[check.addedCount, 'new'],
			[check.updatedCount, 'updated'],
			[keepMissing ? 0 : check.removedCount, 'withdrawn'],
		] as const
	).filter(([count]) => count > 0)
	if (parts.length === 0)
		return changesAnything(check, keepMissing)
			? 'Only relations change'
			: 'Nothing changed since it was last sent; sent again in full'
	return parts
		.map(([count, how], index) =>
			index === 0 ? `${counted(count, 'instance')} ${how}` : `${count.toLocaleString()} ${how}`,
		)
		.join(', ')
}

/** What a ready check asks to look at, in a few words each. */
const notesOf = (check: ImportCheck) => {
	const findings = findingsOf(check)
	const columns = findings
		.filter(finding => finding.state !== 'skipped')
		.reduce((sum, finding) => sum + finding.issues.length, 0)
	const skipped = findings.filter(finding => finding.state === 'skipped').length
	const withoutId = findings.reduce((sum, finding) => sum + finding.rowsWithoutIdentifier, 0)
	return [
		columns > 0 && `${counted(columns, 'column')} not imported`,
		skipped > 0 && `${counted(skipped, 'class', 'classes')} skipped`,
		withoutId > 0 && `${counted(withoutId, 'row')} without an ID`,
	].filter((note): note is string => Boolean(note))
}

const NOTHING_REMOVED = { instances: 0, relations: 0 }

const blank = (file: BatchFile, n: number): BatchLine => ({
	file,
	n,
	state: 'checking',
	what: '',
	sub: '',
	tone: 'normal',
	issues: [],
	usedBy: [],
	removes: NOTHING_REMOVED,
})

/**
 * Every file of the batch as a line: the spreadsheets first, each with where it goes, the mapping
 * it is read with and what its check found; then the mappings, each with the lines that use it.
 */
export const describe = (
	files: BatchFile[],
	checks: Record<string, CheckState | undefined>,
	context: BatchContext,
): BatchLine[] => {
	const lines = ordered(files).map((file, index) => blank(file, index + 1))
	const mappings = lines.filter(line => line.file.kind === 'mapping')
	const targeted = new Map<string, number>()

	const spreadsheets = lines
		.filter(line => line.file.kind === 'spreadsheet')
		.map((line): BatchLine => {
			if (!context.loaded)
				return {
					...line,
					what: 'Waiting for the check',
					sub: 'The spreadsheets of the use case are read first',
				}
			const target = targetOf(line.file, context.sources)
			const mapping = mappingOf(line.file, mappings, target)
			if (!mapping)
				return {
					...line,
					state: 'left-out',
					target,
					what: 'Needs a mapping',
					reason: 'it needs a mapping',
					sub:
						mappings.length === 0
							? 'Drop its mapping (.mapping) with it'
							: 'Choose its mapping on the right',
					tone: 'error',
				}
			const input = inputOf(line.file, target, mapping)
			const planned = { ...line, target, mapping, input }
			const stored = checks[line.file.key]
			const state = stored?.input === input ? stored : undefined

			if (!state || state.status === 'sending') {
				const sent = state?.status === 'sending' ? state.sent : 0
				const total = state?.status === 'sending' ? state.total : line.file.file.size
				return {
					...planned,
					what: 'Sending for the check',
					sub: sentText(sent, total),
					sent: total ? sent / total : 0,
				}
			}
			if (state.status === 'checking')
				return { ...planned, what: 'Checking', sub: `Reading the rows with ${mapping.name}` }
			if (state.status === 'failed')
				return {
					...planned,
					state: 'left-out',
					what: 'Couldn’t be checked',
					sub: state.error,
					tone: 'error',
					error: state.error,
				}

			const check = state.check
			const keepMissing = Boolean(target && line.file.keepMissing)
			const checked = { ...planned, check }
			if (check.importedRowCount === 0)
				return {
					...checked,
					state: 'left-out',
					what: 'Can’t be imported: no row gives an instance',
					reason: 'no row gives an instance',
					sub: 'Fix the mapping or the sheet and drop it again',
					tone: 'error',
					issues: issuesOf(check),
				}
			const twin = target ? targeted.get(target.source.id) : undefined
			if (target) targeted.set(target.source.id, line.n)
			const notes = [
				...notesOf(check),
				twin !== undefined && `updates the same spreadsheet as line ${twin}; the lower one counts`,
			].filter((note): note is string => Boolean(note))
			const how = mapping.kind === 'kept' ? 'kept mapping' : `mapping of line ${mapping.n}`
			const figures = target
				? changesText(check, keepMissing)
				: `${counted(check.relationCount, 'relation')} · ${counted(check.processedRowCount, 'row')}`
			return {
				...checked,
				state: notes.length > 0 ? 'note' : 'ready',
				tone: notes.length > 0 ? 'warning' : 'normal',
				what: target
					? `Updates ${target.source.fileName}`
					: `New spreadsheet: ${counted(check.addedCount + check.updatedCount + check.unchangedCount, 'instance')}`,
				sub: notes.length > 0 ? notes.join(' · ') : `${figures} · ${how}`,
				issues: issuesOf(check),
				removes:
					target && !keepMissing
						? { instances: check.removedCount, relations: check.relationsRemovedCount }
						: NOTHING_REMOVED,
			}
		})

	const described = mappings.map((line): BatchLine => {
		const usedBy = spreadsheets
			.filter(other => other.mapping?.kind === 'file' && other.mapping.key === line.file.key)
			.map(other => other.n)
		return usedBy.length > 0
			? {
					...line,
					state: 'ready',
					usedBy,
					what: `Mapping for ${linesText(usedBy)}`,
					sub: 'Kept with each spreadsheet for its next update',
				}
			: {
					...line,
					state: context.loaded ? 'note' : 'checking',
					tone: context.loaded ? 'warning' : 'normal',
					what: 'Mapping',
					sub: context.loaded ? 'No spreadsheet is read with it' : 'Waiting for the spreadsheets',
				}
	})

	return [...spreadsheets, ...described]
}

/** Whether a line is imported with the batch. */
export const isImportable = (line: BatchLine) =>
	line.file.kind === 'spreadsheet' && (line.state === 'ready' || line.state === 'note')

/** What the batch confirms once for all its files: what it withdraws from the use case. */
export interface Withdrawal {
	lines: number[]
	instances: number
	relations: number
}

/** What the updates of the batch withdraw from the use case; undefined when nothing. */
export const withdrawalOf = (lines: BatchLine[]): Withdrawal | undefined => {
	const removing = lines.filter(
		line => isImportable(line) && line.removes.instances + line.removes.relations > 0,
	)
	if (removing.length === 0) return undefined
	return {
		lines: removing.map(line => line.n),
		instances: removing.reduce((sum, line) => sum + line.removes.instances, 0),
		relations: removing.reduce((sum, line) => sum + line.removes.relations, 0),
	}
}

/** The one button of the batch, and why it waits. */
export const importButton = (lines: BatchLine[], confirmed: boolean) => {
	const checking = lines.filter(line => line.state === 'checking').length
	const ready = lines.filter(isImportable).length
	const withdrawal = withdrawalOf(lines)
	const reason = checking
		? `${counted(checking, 'file is', 'files are')} still being checked.`
		: ready === 0
			? 'No spreadsheet can be imported.'
			: undefined
	return {
		label: `Import ${counted(ready, 'spreadsheet')}`,
		disabled: checking > 0 || ready === 0 || (!!withdrawal && !confirmed),
		reason,
		withdrawal,
	}
}

/**
 * Where importing a spreadsheet stands: the file going to the server, its batch going to the event
 * router, then sent, or failed. Whether the event router applied a batch is shown in the router.
 */
export type ImportState =
	| { status: 'waiting' }
	| { status: 'sending'; sent: number; total: number }
	| { status: 'importing'; applied: number; total: number; retrying?: boolean }
	| { status: 'imported'; result: ImportResult }
	| { status: 'failed'; error: string }

/** Whether a spreadsheet is on its way. */
export const isBusy = (state?: ImportState) =>
	state?.status === 'sending' || state?.status === 'importing'

/**
 * Where a spreadsheet goes once the server answered the upload: sent, or failed with the reason. A
 * batch whose outcome is unknown shows as failed, as importing it again is what settles it.
 */
export const answered = (result: ImportResult): ImportState =>
	result.batch && result.batch.status !== 'sent'
		? {
				status: 'failed',
				error:
					result.batch.reasons[0] ??
					(result.batch.status === 'unknown'
						? 'It is not known whether it reached the event router; import it again.'
						: 'It did not reach the event router; import it again.'),
			}
		: { status: 'imported', result }

/** How far one spreadsheet got, from 0 to 1: sending the file is the first fifth, sending its batch the rest. */
export const shareOf = (state?: ImportState) => {
	if (!state || state.status === 'waiting') return 0
	if (state.status === 'sending') return state.total ? (0.2 * state.sent) / state.total : 0
	if (state.status === 'importing')
		return 0.2 + (state.total ? (0.8 * state.applied) / state.total : 0)
	return 1
}

/** How far the batch got, from 0 to 1: the spreadsheets done, and the share of the one running. */
export const batchShare = (order: string[], states: Record<string, ImportState | undefined>) =>
	order.length === 0 ? 1 : order.reduce((sum, key) => sum + shareOf(states[key]), 0) / order.length

/**
 * What a sent spreadsheet did, in one line: new or updated against what it sent before, with
 * rows left out and unused parts of the mapping as a warning.
 */
export const outcomeText = (
	line: BatchLine,
	state: Extract<ImportState, { status: 'imported' }>,
): { text: string; tone: 'normal' | 'warning' } => {
	const result = state.result
	const changed = result.addedNodeCount + result.updatedNodeCount
	const leftOut = result.processedRowCount - result.importedRowCount
	const text = line.target
		? `Updated · ${counted(changed, 'instance')} new or changed, ${result.withdrawnNodeCount.toLocaleString()} withdrawn`
		: `New · ${counted(changed, 'instance')}, ${counted(result.addedRelationCount, 'relation')}`
	const sent = 'sent to the event router'
	const warnings = [
		leftOut > 0 && `${counted(leftOut, 'row')} left out`,
		result.unresolvedReferences.length > 0 &&
			`${counted(result.unresolvedReferences.length, 'part')} of the mapping not used`,
	].filter(Boolean)
	return {
		text: [text, sent, ...warnings].join(' · '),
		tone: warnings.length > 0 ? 'warning' : 'normal',
	}
}
