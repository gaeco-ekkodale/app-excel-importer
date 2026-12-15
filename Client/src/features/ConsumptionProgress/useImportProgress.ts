// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useRef, useState } from 'react'
import { isBusy } from './progressActivities'
import { type ConsumptionProgress, useConsumptionProgress } from './useConsumptionProgress'

/** What the service sent lately, for following an import without re-rendering. */
export interface ProgressTrack {
	progress?: ConsumptionProgress
	/** Counts the messages received. */
	seq: number
	/** Called after each message. */
	listeners: Set<() => void>
}

/** The streams of the service, by their source. */
export type Streams = Partial<Record<string, ConsumptionProgress>>

/**
 * Follows the progress hub of the service: how far it is with sending imports and with taking over
 * guidelines, ontologies, access rights and use cases, as state for the page and as a track for
 * following an import. Once a stream is through, what it changes is read again.
 */
export const useImportProgress = (onSourcesChanged: () => void, onUseCasesChanged: () => void) => {
	const track = useRef<ProgressTrack>({ seq: 0, listeners: new Set() })
	const [current, setCurrent] = useState<Streams>({})
	const previous = useRef<Streams>({})

	useConsumptionProgress(`${import.meta.env.VITE_API_URL}/hubs/progress`, streams => {
		for (const progress of streams) {
			const before = previous.current[progress.source]
			previous.current[progress.source] = progress
			if (progress.source === 'imports') {
				track.current.seq++
				track.current.progress = progress
				track.current.listeners.forEach(listener => listener())
			}
			// Through. A small batch between two messages shows only in a changed applied (a count or a
			// read position); on connecting there is nothing to compare with.
			const through =
				!isBusy(progress) &&
				before &&
				(isBusy(before) ||
					before.applied !== progress.applied ||
					before.subjectId !== progress.subjectId)
			if (through && progress.source === 'imports') onSourcesChanged()
			if (through && progress.source === 'useCases') onUseCasesChanged()
			// Which use cases and spreadsheets are listed depends on the rights.
			if (through && progress.source === 'accessRights') {
				onUseCasesChanged()
				onSourcesChanged()
			}
		}
		setCurrent(Object.fromEntries(streams.map(progress => [progress.source, progress])))
	})

	return { current, track }
}

/** Reports the sending of an import while its request runs, with each message of the hub; returns what stops it. */
export const followSending = (
	track: ProgressTrack,
	fromSeq: number,
	subjectId: string | undefined,
	onProgress: (progress: ConsumptionProgress) => void,
) => {
	const listener = () => {
		const progress = track.progress
		if (track.seq <= fromSeq || !progress || progress.pending === 0) return
		if (!subjectId || progress.subjectId === subjectId) onProgress(progress)
	}
	track.listeners.add(listener)
	return () => {
		track.listeners.delete(listener)
	}
}
