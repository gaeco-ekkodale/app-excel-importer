// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { HttpTransportType, HubConnectionBuilder, LogLevel } from '@microsoft/signalr'
import { useEffect, useRef } from 'react'

/** Server method carrying the progress of every event stream. */
const PROGRESS_CHANGED_EVENT = 'ProgressChanged'

/** How far the service is with one stream of events it consumes or sends. */
export type ConsumptionProgress = {
	/** The stream, e.g. `guidelines` consumed or `imports` sent. */
	source: string
	/** Events not applied or not sent yet; 0 when caught up. */
	pending: number
	/**
	 * For `imports` the events sent since the producer was last idle. For the projections their read
	 * position: not a count, but it changes whenever they applied something.
	 */
	applied: number
	/** For `imports` the import source being sent or sent last; null for the projections. */
	subjectId: string | null
	/** For `imports` true while the broker cannot be reached; false for the projections. */
	retrying: boolean
	/** True while a projection rebuilds from its topic. */
	rereading: boolean
}

/**
 * Follows the progress hub of a service: `onProgress` receives the state of every stream on
 * connecting and whenever it changed.
 *
 * The connection carries no token: the messages hold counts and IDs only, names come from the
 * authenticated API. Without the hub everything still works, the user only sees no progress.
 *
 * @param hubUrl - The full URL of the hub.
 * @param onProgress - Called with the state of every stream.
 */
export const useConsumptionProgress = (
	hubUrl: string,
	onProgress: (progress: ConsumptionProgress[]) => void,
) => {
	const onProgressRef = useRef(onProgress)

	useEffect(() => {
		onProgressRef.current = onProgress
	})

	useEffect(() => {
		let abandoned = false

		// Web sockets only and without credentials, like the graph hub of the InstanceService: the
		// service answers any origin with a wildcard, which a browser rejects with credentials.
		const connection = new HubConnectionBuilder()
			.withUrl(hubUrl, { withCredentials: false, transport: HttpTransportType.WebSockets })
			.configureLogging(LogLevel.Warning)
			.withAutomaticReconnect()
			.build()

		connection.on(PROGRESS_CHANGED_EVENT, (progress: ConsumptionProgress[]) =>
			onProgressRef.current(progress),
		)

		connection.start().catch(error => {
			// Stopping a connection that is still starting rejects the start.
			if (!abandoned) console.error('Consumption progress unavailable:', error)
		})

		return () => {
			abandoned = true
			connection
				.stop()
				.catch(error => console.error('Failed to close the progress connection:', error))
		}
	}, [hubUrl])
}
