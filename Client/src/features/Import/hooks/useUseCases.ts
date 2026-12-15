// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useCallback, useEffect, useState } from 'react'
import { fetchAssignedCount, fetchUseCases, type UseCase } from '../../../api/importApi'

interface UseCasesState {
	useCases: UseCase[]
	isLoading: boolean
	error: string | null
	/** The list is empty because the app is assigned to no use case in PlatformConfig. */
	unassigned: boolean
}

/**
 * Loads the use cases offered in the import form's dropdown. Loaded when the module mounts and
 * again by {@link reload}, once the server has taken over changed use cases. When none is offered,
 * also asks whether the app is assigned to any.
 */
export const useUseCases = (token?: string) => {
	const [state, setState] = useState<UseCasesState>({
		useCases: [],
		isLoading: true,
		error: null,
		unassigned: false,
	})
	const [loads, setLoads] = useState(0)

	useEffect(() => {
		let cancelled = false

		const load = async () => {
			// A reload keeps the list, so the dropdown stays usable meanwhile.
			setState(current => ({ ...current, isLoading: current.useCases.length === 0, error: null }))

			try {
				const useCases = await fetchUseCases(token)
				const unassigned = useCases.length === 0 && (await fetchAssignedCount(token)) === 0
				if (!cancelled) setState({ useCases, isLoading: false, error: null, unassigned })
			} catch (caught) {
				if (cancelled) return

				const message =
					caught instanceof Error ? caught.message : 'The use cases could not be loaded.'
				setState({ useCases: [], isLoading: false, error: message, unassigned: false })
			}
		}

		void load()

		// Guards against a state update after the module was unmounted mid-request.
		return () => {
			cancelled = true
		}
	}, [token, loads])

	const reload = useCallback(() => setLoads(count => count + 1), [])

	return { ...state, reload }
}
