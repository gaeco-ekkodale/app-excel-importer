// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useEffect, useMemo, useRef, useState, type RefObject } from 'react'
import {
	checkImport,
	ImportError,
	replaceSpreadsheet,
	uploadExcel,
	type ImportSource,
	type UploadProgress,
} from '../../../api/importApi'
import { followSending, type ProgressTrack } from '../../ConsumptionProgress/useImportProgress'
import {
	answered,
	describe,
	isImportable,
	ordered,
	type BatchContext,
	type BatchFile,
	type BatchLine,
	type CheckState,
	type ImportState,
} from '../batch'
import { kindOf } from '../files'

/** Open: files are checked and wait. Importing, then done: the card sums up until closed. */
export type BatchPhase = 'open' | 'importing' | 'done'

/** A file that was dropped but is neither a spreadsheet nor a mapping, and why. */
export interface IgnoredFile {
	name: string
	why: string
}

/** One spreadsheet to import, as the batch hands it over. */
interface Step {
	key: string
	line: BatchLine
}

const isAbort = (error: unknown) => error instanceof DOMException && error.name === 'AbortError'

/** What went wrong, in the words of the server where it said any. */
const errorText = (error: unknown) =>
	error instanceof ImportError
		? error.message
		: error instanceof TypeError
			? 'The server could not be reached.'
			: error instanceof Error
				? error.message
				: String(error)

/** Calls back at most every half per cent, so that a large file does not render on every chunk. */
const throttled = (report: UploadProgress): UploadProgress => {
	let last = -1
	return (sent, total) => {
		const step = Math.floor((sent / total) * 200)
		if (step === last) return
		last = step
		report(sent, total)
	}
}

let batchKeys = 0

interface UseBatchOptions {
	useCaseId: string
	token?: string
	context: BatchContext
	track: RefObject<ProgressTrack>
	/** Files that were all ignored, so that no batch shows them. */
	onIgnoredAlone: (ignored: IgnoredFile[]) => void
	/** Called once the batch is through, to read the spreadsheets again. */
	onImported: () => void
}

/**
 * The dropped files as one batch: each spreadsheet is checked as soon as it knows its mapping and
 * where it goes, the lines say what it would do, and Import sends them one after the other, each
 * once the one before is sent, so the router gets their batches in the order of the lines. A
 * spreadsheet that fails does not stop the others; those before stay sent.
 */
export const useBatch = ({
	useCaseId,
	token,
	context,
	track,
	onIgnoredAlone,
	onImported,
}: UseBatchOptions) => {
	const [files, setFiles] = useState<BatchFile[]>([])
	const [checks, setChecks] = useState<Record<string, CheckState>>({})
	const [ignored, setIgnored] = useState<IgnoredFile[]>([])
	const [confirmed, setConfirmed] = useState(false)
	const [dropped, setDropped] = useState(false)
	const [phase, setPhase] = useState<BatchPhase>('open')
	const [order, setOrder] = useState<Step[]>([])
	/** The lines as they were when Import was pressed, for the summary. */
	const [atImport, setAtImport] = useState<BatchLine[]>([])
	const [running, setRunning] = useState<Record<string, ImportState>>({})
	const [finishedAt, setFinishedAt] = useState<Date>()
	const controllers = useRef(new Map<string, AbortController>())
	const lifetime = useRef(new AbortController())

	const lines = useMemo(() => describe(files, checks, context), [files, checks, context])
	const linesRef = useRef(lines)
	useEffect(() => {
		linesRef.current = lines
	})

	useEffect(() => {
		const alive = new AbortController()
		lifetime.current = alive
		const checking = controllers.current
		return () => {
			// A running import is left to finish on the server; checks, the wait for the event
			// router and what waits are stopped.
			alive.abort()
			checking.forEach(controller => controller.abort())
			checking.clear()
		}
	}, [])

	// Closing or reloading the tab would lose what is dropped and not imported yet.
	const unsaved = files.length > 0 && phase !== 'done'
	useEffect(() => {
		if (!unsaved) return
		const warn = (event: BeforeUnloadEvent) => event.preventDefault()
		window.addEventListener('beforeunload', warn)
		return () => window.removeEventListener('beforeunload', warn)
	}, [unsaved])

	const setCheck = (key: string, state: CheckState) =>
		setChecks(current => ({ ...current, [key]: state }))

	const startCheck = (line: BatchLine) => {
		const input = line.input
		const mapping = line.mapping
		if (!input || !mapping) return
		const key = line.file.key
		const mappingFile =
			mapping.kind === 'file' ? files.find(file => file.key === mapping.key)?.file : undefined
		const controller = new AbortController()
		controllers.current.get(key)?.abort()
		controllers.current.set(key, controller)
		const total = line.file.file.size + (mappingFile?.size ?? 0)
		setCheck(key, { input, status: 'sending', sent: 0, total })
		const progress = throttled((sent, all) =>
			setCheck(
				key,
				sent < all ? { input, status: 'sending', sent, total: all } : { input, status: 'checking' },
			),
		)
		checkImport({
			excelFile: line.file.file,
			mappingFile: mappingFile ?? null,
			useCaseId,
			importSourceId: line.target?.source.id,
			sheet: line.file.sheet,
			token,
			onUploadProgress: progress,
			signal: controller.signal,
		})
			.then(check => setCheck(key, { input, status: 'done', check }))
			.catch(error => {
				if (!isAbort(error)) setCheck(key, { input, status: 'failed', error: errorText(error) })
			})
			.finally(() => {
				if (controllers.current.get(key) === controller) controllers.current.delete(key)
			})
	}

	// Every spreadsheet whose input changed - dropped, its mapping or target chosen, the
	// spreadsheets of the use case read - is checked again; a check of the old input is stopped.
	const stale =
		phase === 'open'
			? lines.filter(line => line.input && checks[line.file.key]?.input !== line.input)
			: []
	const staleKeys = stale.map(line => `${line.file.key}:${line.input}`).join(',')
	useEffect(() => {
		if (staleKeys) stale.forEach(startCheck)
		// Started once per input; `stale` and `startCheck` follow from it.
		// eslint-disable-next-line react-hooks/exhaustive-deps
	}, [staleKeys])

	const forget = (key: string) => {
		controllers.current.get(key)?.abort()
		controllers.current.delete(key)
		setChecks(current => {
			const rest = { ...current }
			delete rest[key]
			return rest
		})
	}

	const reset = () => {
		controllers.current.forEach(controller => controller.abort())
		controllers.current.clear()
		setFiles([])
		setChecks({})
		setIgnored([])
		setConfirmed(false)
		setDropped(false)
		setPhase('open')
		setOrder([])
		setAtImport([])
		setRunning({})
		setFinishedAt(undefined)
	}

	/**
	 * Takes files into the batch. A file named like one already listed takes its line; one that is
	 * neither a spreadsheet nor a mapping is named under the batch. Returns the keys of the new lines.
	 */
	const add = (incoming: File[], how: { dropped?: boolean; replacing?: ImportSource } = {}) => {
		if (phase === 'importing') return []
		const current = phase === 'done' ? [] : files
		if (phase === 'done') reset()
		const skipped: IgnoredFile[] = []
		let next = [...current]
		const added: BatchFile[] = []
		for (const file of incoming) {
			const kind = kindOf(file)
			if (!kind) {
				skipped.push({ name: file.name, why: 'not a spreadsheet (.xlsx) or a mapping (.mapping)' })
				continue
			}
			const batchFile: BatchFile = {
				key: `file-${++batchKeys}`,
				file,
				kind,
				replacing: kind === 'spreadsheet' ? how.replacing?.id : undefined,
			}
			const same = next.findIndex(other => other.file.name === file.name)
			if (same >= 0) {
				const previous = next[same]
				forget(previous.key)
				// The choices made on the line stay with it.
				next[same] = {
					...batchFile,
					chosen: previous.chosen,
					mapping: previous.mapping,
					sheet: previous.sheet,
					keepMissing: previous.keepMissing,
					replacing: batchFile.replacing ?? previous.replacing,
				}
				// A mapping dropped again stays the one chosen for the spreadsheets that chose it.
				if (kind === 'mapping')
					next = next.map(other =>
						other.mapping === previous.key ? { ...other, mapping: batchFile.key } : other,
					)
			} else next.push(batchFile)
			added.push(batchFile)
		}
		if (next.length === 0) {
			if (skipped.length > 0) onIgnoredAlone(skipped)
			return []
		}
		setFiles(next)
		setIgnored(skipped)
		if (how.dropped) setDropped(true)
		return ordered(added).map(batchFile => batchFile.key)
	}

	const remove = (key: string) => {
		forget(key)
		const next = files
			.filter(file => file.key !== key)
			.map(file => (file.mapping === key ? { ...file, mapping: undefined } : file))
		if (next.length === 0) reset()
		else setFiles(next)
	}

	const update = (key: string, change: Partial<BatchFile>) =>
		setFiles(current => current.map(file => (file.key === key ? { ...file, ...change } : file)))

	/** Checks a spreadsheet once more, after the server could not. */
	const retry = (key: string) => {
		const line = linesRef.current.find(other => other.file.key === key)
		if (line) startCheck(line)
	}

	/** Where a spreadsheet goes: the one it updates, or null for a new one. */
	const choose = (key: string, updates: string | null) =>
		update(key, { chosen: updates, sheet: undefined })

	/** The mapping a spreadsheet is read with: a mapping of the batch, or the one kept from last time. */
	const chooseMapping = (key: string, mapping: string) => update(key, { mapping })

	const chooseSheet = (key: string, sheet: string) => update(key, { sheet })

	const keepMissing = (key: string, keep: boolean) => update(key, { keepMissing: keep })

	const setStep = (key: string, state: ImportState) =>
		setRunning(current => ({ ...current, [key]: state }))

	const importStep = async ({ key, line }: Step) => {
		const check = line.check
		const target = line.target
		const mapping = line.mapping
		const mappingFile =
			mapping?.kind === 'file' ? files.find(file => file.key === mapping.key)?.file : undefined
		const fromSeq = track.current.seq
		setStep(key, {
			status: 'sending',
			sent: 0,
			total: line.file.file.size + (mappingFile?.size ?? 0),
		})
		const report = throttled((sent, total) =>
			setStep(
				key,
				sent < total
					? { status: 'sending', sent, total }
					: { status: 'importing', applied: 0, total: 0 },
			),
		)
		const onProgress = (progress: { applied: number; pending: number; retrying: boolean }) =>
			setStep(key, {
				status: 'importing',
				applied: progress.applied,
				total: progress.applied + progress.pending,
				retrying: progress.retrying,
			})
		const stop = followSending(track.current, fromSeq, target?.source.id, onProgress)
		try {
			const sheet = check?.sheet
			const result = target
				? await replaceSpreadsheet({
						importSourceId: target.source.id,
						excelFile: line.file.file,
						mappingFile: mappingFile ?? null,
						keepMissing: line.file.keepMissing,
						sheet,
						token,
						onUploadProgress: report,
					})
				: mappingFile
					? await uploadExcel({
							excelFile: line.file.file,
							mappingFile,
							useCaseId,
							sheet,
							token,
							onUploadProgress: report,
						})
					: undefined
			stop()
			if (!result) return setStep(key, { status: 'failed', error: 'It has no mapping.' })
			setStep(key, answered(result))
		} catch (error) {
			stop()
			if (!isAbort(error)) setStep(key, { status: 'failed', error: errorText(error) })
		}
	}

	const run = async (steps: Step[]) => {
		setPhase('importing')
		for (const step of steps) {
			if (lifetime.current.signal.aborted) return
			await importStep(step)
		}
		setFinishedAt(new Date())
		setPhase('done')
		onImported()
	}

	/** Imports every spreadsheet that is ready, in the order of the lines. */
	const start = () => {
		const steps = linesRef.current.filter(isImportable).map(line => ({ key: line.file.key, line }))
		setAtImport(linesRef.current)
		setOrder(steps)
		setRunning(
			Object.fromEntries(steps.map(step => [step.key, { status: 'waiting' } as ImportState])),
		)
		void run(steps)
	}

	/** Imports a spreadsheet once more that failed. */
	const retryImport = (key: string) => {
		const step = order.find(other => other.key === key)
		if (!step) return
		setStep(key, { status: 'waiting' })
		void run([step])
	}

	return {
		files,
		lines,
		ignored,
		confirmed,
		setConfirmed,
		dropped,
		phase,
		order,
		atImport,
		running,
		finishedAt,
		add,
		remove,
		retry,
		choose,
		chooseMapping,
		chooseSheet,
		keepMissing,
		start,
		retryImport,
		close: reset,
	}
}

export type Batch = ReturnType<typeof useBatch>
