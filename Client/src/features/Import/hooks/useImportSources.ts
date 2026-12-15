// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useCallback, useEffect, useRef, useState } from 'react'
import {
	deleteSpreadsheet,
	fetchImportSources,
	ImportError,
	type ImportSource,
} from '../../../api/importApi'
import { notify } from '../../progress/progressBoard'

interface ImportSourcesState {
	sources: ImportSource[]
	/** The use case {@link sources} were loaded for. */
	useCaseId: string
	isLoading: boolean
	error: string | null
}

const initialState: ImportSourcesState = {
	sources: [],
	useCaseId: '',
	isLoading: false,
	error: null,
}

/**
 * The spreadsheets feeding one use case, with the two things that can be done to them from the
 * list: reloading it and removing one.
 *
 * Replacing a file is not here - it runs through the upload form, because it needs the same two
 * file pickers and the same feedback.
 */
export const useImportSources = (useCaseId: string, token?: string) => {
	const [state, setState] = useState<ImportSourcesState>(initialState)

	// Numbers every load, so only the latest one may set the list. Switching use case while a load
	// is still running would otherwise let the older response land last and show the previous use
	// case's spreadsheets - which could then be replaced or removed from the wrong use case.
	const latestRequest = useRef(0)

	/** Loads the list for the selected use case; only the latest request may set it. */
	const load = useCallback(
		async (request: number) => {
			try {
				const sources = await fetchImportSources(useCaseId, token)
				if (request !== latestRequest.current) return
				setState({ sources, useCaseId, isLoading: false, error: null })
			} catch (error) {
				if (request !== latestRequest.current) return
				const message =
					error instanceof ImportError
						? error.message
						: 'The uploaded spreadsheets could not be loaded.'

				// Kept out of the notices: an empty list with an explanation under it is enough,
				// and this refreshes after every import.
				setState({ sources: [], useCaseId, isLoading: false, error: message })
			}
		},
		[useCaseId, token],
	)

	const refresh = useCallback(async () => {
		const request = ++latestRequest.current

		// No use case selected yet, so there is nothing to list rather than something to fail at.
		if (!useCaseId) {
			setState(initialState)
			return
		}

		// Kept while reloading the same use case, so the duplicate check still has something to
		// compare against. Emptied when the use case changed: those entries belong to the old one.
		setState(previous => ({
			sources: previous.useCaseId === useCaseId ? previous.sources : [],
			useCaseId,
			isLoading: true,
			error: null,
		}))

		await load(request)
	}, [useCaseId, load])

	// A different use case empties the list and shows it as loading straight away. Adjusted while
	// rendering rather than from the effect below, so no render ever shows the previous use case's
	// spreadsheets - which could then be replaced or removed from the wrong use case.
	if (state.useCaseId !== useCaseId) {
		setState(useCaseId ? { sources: [], useCaseId, isLoading: true, error: null } : initialState)
	}

	// Loads whenever the use case or the token changes. Numbering the request here as well
	// supersedes a load still running for the previous use case.
	useEffect(() => {
		const request = ++latestRequest.current
		if (useCaseId) void load(request)
	}, [useCaseId, load])

	// The refresh for the use case selected now, not the one selected when a removal started. The
	// user can switch use case while a removal is still running, and refreshing the old one
	// afterwards would supersede the new use case's load and show the previous use case's list.
	const latestRefresh = useRef(refresh)
	useEffect(() => {
		latestRefresh.current = refresh
	}, [refresh])

	/**
	 * Withdraws everything a spreadsheet brought in, as an empty batch, and removes it from the list.
	 * Confirmed by the caller - this only reports what happened.
	 */
	const remove = useCallback(
		async (source: ImportSource) => {
			try {
				const result = await deleteSpreadsheet(source.id, token)

				notify({
					severity: 'success',
					title: `Removed ${source.fileName}`,
					detail: result.batch
						? `The event router withdraws its ${result.withdrawnNodeCount.toLocaleString()} instances.`
						: 'Nothing of it had reached the use case.',
				})
			} catch (error) {
				notify({
					severity: 'error',
					title: error instanceof ImportError ? error.message : `${source.fileName} could not be removed.`,
				})
			} finally {
				// Refreshed either way: the list shows that it went, or that it is still there.
				await latestRefresh.current()
			}
		},
		[token],
	)

	return { sources: state.sources, isLoading: state.isLoading, error: state.error, refresh, remove }
}
