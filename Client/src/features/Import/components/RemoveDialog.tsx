// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { Box, Button, CircularProgress, Dialog, DialogActions, DialogContent, DialogTitle, Stack, Typography } from '@mui/material'
import { useEffect, useState } from 'react'
import { checkRemoval, ImportError, type ImportSource, type RemovalCheck } from '../../../api/importApi'

interface RemoveDialogProps {
	token?: string
	/** The spreadsheet to remove; the dialog is open while there is one. */
	source: ImportSource | null
	onCancel: () => void
	onConfirm: (source: ImportSource) => void
}

/** The check of one spreadsheet's removal, by the spreadsheet it was made for. */
type Checked = { sourceId: string; check: RemovalCheck | null; error: string | null }

/**
 * Asks before a spreadsheet is removed, saying what it withdraws - by class and number, as the
 * server works it out. The event router archives an instance once no source brings it in any more.
 */
const RemoveDialog = ({ token, source, onCancel, onConfirm }: RemoveDialogProps) => {
	const [checked, setChecked] = useState<Checked | null>(null)

	useEffect(() => {
		if (!source) return
		let current = true
		checkRemoval(source.id, token)
			.then(check => current && setChecked({ sourceId: source.id, check, error: null }))
			.catch((caught: unknown) =>
				current &&
				setChecked({
					sourceId: source.id,
					check: null,
					error: caught instanceof ImportError ? caught.message : 'What would be withdrawn could not be worked out.',
				}),
			)
		return () => {
			current = false
		}
	}, [source, token])

	// Only the answer for the spreadsheet shown; another one's is stale.
	const shown = checked && source && checked.sourceId === source.id ? checked : null
	const check = shown?.check ?? null

	return (
		<Dialog open={source !== null} onClose={onCancel} maxWidth='sm' fullWidth slotProps={{ paper: { sx: { borderRadius: '14px' } } }}>
			<DialogTitle sx={{ fontWeight: 700 }}>Remove {source?.fileName}?</DialogTitle>
			<DialogContent sx={{ display: 'flex', flexDirection: 'column', gap: 2 }}>
				<Typography variant='body2' sx={{ color: '#3D4757', lineHeight: 1.6 }}>
					The spreadsheet withdraws everything it brought in, and leaves the list once that is sent. The event router
					archives what no other source brings in.
				</Typography>

				{!shown && (
					<Stack direction='row' spacing={1.5} sx={{ alignItems: 'center' }}>
						<CircularProgress size={18} />
						<Typography variant='body2' sx={{ color: 'text.secondary' }}>
							Working out what would be withdrawn…
						</Typography>
					</Stack>
				)}

				{shown?.error && (
					<Typography variant='body2' sx={{ color: 'error.main' }}>
						{shown.error} Removing withdraws every instance and relation the spreadsheet brought in.
					</Typography>
				)}

				{check && (
					<Box sx={{ border: 1, borderColor: '#F1C9C4', bgcolor: '#FDF4F3', borderRadius: '10px', p: 2, display: 'flex', flexDirection: 'column', gap: 0.75 }}>
						<Typography sx={{ fontSize: 14, fontWeight: 600, color: '#A3271F' }}>
							{check.removedCount === 0
								? 'No instance is withdrawn'
								: `Withdrawn: ${check.removedCount.toLocaleString()} instances, with their relations`}
						</Typography>
						{check.removedByClassification.map(entry => (
							<Stack key={entry.classificationIdentifier} direction='row' sx={{ justifyContent: 'space-between' }}>
								<Typography variant='body2' sx={{ color: '#3D4757' }}>
									{classLabel(entry.classificationIdentifier)}
								</Typography>
								<Typography variant='body2' sx={{ fontWeight: 600 }}>
									{entry.count.toLocaleString()}
								</Typography>
							</Stack>
						))}
						{check.relationsRemovedCount > 0 && (
							<Typography variant='body2' sx={{ color: '#3D4757' }}>
								and {check.relationsRemovedCount.toLocaleString()} relations.
							</Typography>
						)}
						{check.removedCount > 0 && (
							<Typography variant='body2' sx={{ color: '#6B2A23', mt: 0.5, lineHeight: 1.5 }}>
								An instance another source brings in stays, without the values this spreadsheet gave it.
							</Typography>
						)}
					</Box>
				)}
			</DialogContent>
			<DialogActions sx={{ px: 3, pb: 2.5 }}>
				<Button onClick={onCancel} sx={{ color: 'text.primary' }}>
					Cancel
				</Button>
				<Button
					variant='contained'
					color='error'
					disabled={!shown}
					onClick={() => source && onConfirm(source)}
				>
					{check && check.removedCount > 0 ? `Remove and withdraw ${check.removedCount.toLocaleString()} instances` : 'Remove'}
				</Button>
			</DialogActions>
		</Dialog>
	)
}

/** The name of a class from its IRI: what follows its last slash or hash. */
const classLabel = (identifier: string) => identifier.split(/[/#]/).filter(Boolean).pop() ?? identifier

export default RemoveDialog
