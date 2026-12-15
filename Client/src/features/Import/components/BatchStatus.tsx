// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { Box, CircularProgress, Stack, Typography } from '@mui/material'
import type { BatchReport } from '../../../api/importApi'

/** What became of the latest batch of a spreadsheet, when it did not simply go out. */
const batchStatusText = (batch: BatchReport) => {
	const removal = batch.kind === 'withdrawal'
	switch (batch.status) {
		case 'sending':
			return removal ? 'The removal is being sent' : 'The last import is being sent'
		case 'unknown':
			return removal
				? 'Not known whether the removal reached the event router; remove it again'
				: 'Not known whether the last import reached the event router; import it again'
		default:
			return removal
				? 'The removal did not reach the event router'
				: 'The last import did not reach the event router'
	}
}

/**
 * The latest batch of a spreadsheet while it is sent, or when sending it failed; nothing once it was
 * sent. Whether the event router applied it is shown in the router. With `reasons`, the reasons are
 * listed below.
 */
const BatchStatus = ({ batch, reasons = false }: { batch?: BatchReport | null; reasons?: boolean }) => {
	if (!batch || batch.status === 'sent') return null
	const sending = batch.status === 'sending'

	return (
		<Box sx={{ mt: 0.25, minWidth: 0 }}>
			<Stack
				direction='row'
				spacing={0.75}
				sx={{ alignItems: 'center' }}
				title={reasons ? undefined : batch.reasons.join(' · ') || undefined}
			>
				{sending && <CircularProgress size={10} />}
				<Typography
					noWrap={!reasons}
					variant='caption'
					sx={{ color: sending ? 'text.secondary' : 'error.main', fontWeight: reasons ? 600 : undefined }}
				>
					{batchStatusText(batch)}
				</Typography>
			</Stack>
			{reasons && batch.reasons.length > 0 && (
				<Box component='ul' sx={{ m: 0, mt: 0.5, pl: 2.25, maxHeight: 160, overflow: 'auto' }}>
					{batch.reasons.map(reason => (
						<Typography
							key={reason}
							component='li'
							variant='caption'
							sx={{ display: 'list-item', color: '#A3271F', lineHeight: 1.5 }}
						>
							{reason}
						</Typography>
					))}
				</Box>
			)}
		</Box>
	)
}

export default BatchStatus
