// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useRef, type ReactNode } from 'react'
import { Box, IconButton, Paper, Tooltip, Typography } from '@mui/material'
import DeleteOutlinedIcon from '@mui/icons-material/DeleteOutlined'
import SyncIcon from '@mui/icons-material/Sync'
import type { ImportSource } from '../../../api/importApi'
import { ACCEPTED_EXTENSIONS, formatDate } from '../files'
import BatchStatus from './BatchStatus'

interface SpreadsheetDetailsProps {
	source: ImportSource
	/** Whether it may be updated and removed now; not while a batch is imported. */
	mayChange: boolean
	/** A new file for it, perhaps with a mapping, which goes into the batch. */
	onUpdate: (source: ImportSource, files: File[]) => void
	onRemove: (source: ImportSource) => void
}

/** One figure of what the spreadsheet brings in. */
const Figure = ({ value, label }: { value?: number; label: string }) => (
	<Box sx={{ px: 1.5, py: 1.25, borderRadius: '10px', bgcolor: '#F5F7FA', minWidth: 0 }}>
		<Typography sx={{ fontSize: 18, fontWeight: 700, lineHeight: 1.2 }}>
			{value === undefined ? '-' : value.toLocaleString()}
		</Typography>
		<Typography variant='caption' color='text.secondary' sx={{ lineHeight: 1.3, display: 'block' }}>
			{label}
		</Typography>
	</Box>
)

const Fact = ({ label, value }: { label: string; value: string }) => (
	<Box sx={{ display: 'flex', gap: 2, py: 0.5 }}>
		<Typography variant='body2' color='text.secondary' sx={{ width: 110, flex: 'none' }}>
			{label}
		</Typography>
		<Typography variant='body2' sx={{ minWidth: 0, overflowWrap: 'anywhere' }}>
			{value}
		</Typography>
	</Box>
)

/** One action of the spreadsheet, as an icon. */
const Action = ({
	title,
	colour,
	onClick,
	children,
}: {
	title: string
	colour?: 'primary' | 'error'
	onClick: () => void
	children: ReactNode
}) => (
	<Tooltip title={title}>
		<IconButton
			aria-label={title}
			onClick={onClick}
			sx={{
				width: 36,
				height: 36,
				border: 1,
				borderRadius: 2,
				borderColor: colour === 'error' ? '#F1C9C4' : '#D5DAE3',
				color: colour === 'error' ? '#A3271F' : colour === 'primary' ? 'primary.main' : '#3D4757',
			}}
		>
			{children}
		</IconButton>
	</Tooltip>
)

/**
 * The chosen spreadsheet: what it last sent, how it was read, its latest batch unless it went out,
 * and what can be done with it. Whether the event router applied the batch is shown in the router.
 */
const SpreadsheetDetails = ({
	source,
	mayChange,
	onUpdate,
	onRemove,
}: SpreadsheetDetailsProps) => {
	const input = useRef<HTMLInputElement>(null)

	return (
		<Paper variant='outlined' sx={{ borderRadius: '12px', px: 2.5, py: 2.25 }}>
			<Box sx={{ display: 'flex', alignItems: 'flex-start', gap: 1 }}>
				<Box sx={{ flex: 1, minWidth: 0 }}>
					<Typography
						sx={{
							fontSize: 11.5,
							fontWeight: 600,
							letterSpacing: '0.6px',
							color: 'text.secondary',
						}}
					>
						SPREADSHEET
					</Typography>
					<Typography
						component='h2'
						sx={{ fontSize: 18, fontWeight: 700, lineHeight: 1.3, overflowWrap: 'anywhere' }}
					>
						{source.fileName || source.id}
					</Typography>
				</Box>
				{mayChange && (
					<>
						<input
							ref={input}
							type='file'
							multiple
							hidden
							accept={ACCEPTED_EXTENSIONS.join(',')}
							onChange={event => {
								const files = Array.from(event.target.files ?? [])
								if (files.length > 0) onUpdate(source, files)
								event.target.value = ''
							}}
						/>
						<Action
							title='Update with a new file'
							colour='primary'
							onClick={() => input.current?.click()}
						>
							<SyncIcon fontSize='small' />
						</Action>
						<Action
							title={`Remove ${source.fileName}`}
							colour='error'
							onClick={() => onRemove(source)}
						>
							<DeleteOutlinedIcon fontSize='small' />
						</Action>
					</>
				)}
			</Box>
			<Box
				sx={{ display: 'grid', gridTemplateColumns: 'repeat(2, minmax(0, 1fr))', gap: 1, mt: 2 }}
			>
				<Figure value={source.nodeCount} label='instances sent' />
				<Figure value={source.relationCount} label='relations' />
			</Box>
			{source.batch && source.batch.status !== 'sent' && (
				<Box sx={{ mt: 1.5 }}>
					<BatchStatus batch={source.batch} reasons />
				</Box>
			)}
			<Box sx={{ mt: 1.5 }}>
				<Fact label='Mapping' value={source.mappingFileName || 'Not recorded'} />
				{source.hasMapping === false && (
					<Typography variant='caption' color='text.secondary' sx={{ display: 'block', mb: 0.5 }}>
						Not kept: an update needs it again.
					</Typography>
				)}
				<Fact label='Worksheet' value={source.sheetName || 'The first'} />
				<Fact label='First imported' value={formatDate(source.createdAt)} />
				<Fact label='Last imported' value={formatDate(source.updatedAt)} />
			</Box>
		</Paper>
	)
}

export default SpreadsheetDetails
