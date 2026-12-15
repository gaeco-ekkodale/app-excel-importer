// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { Box, Typography, alpha } from '@mui/material'
import FileUploadOutlinedIcon from '@mui/icons-material/FileUploadOutlined'
import { useId, useState, type ReactNode } from 'react'
import { ACCEPTED_EXTENSIONS } from '../files'

interface FileDropProps {
	title: string
	hint: ReactNode
	/** Takes every file dropped or chosen; the batch names those it cannot use. */
	onFiles: (files: File[]) => void
	height?: number
	/** One row beside the icon, while a batch is open. */
	compact?: boolean
	disabled?: boolean
}

/**
 * Takes spreadsheets and mappings, one or several at once, dropped or chosen; it looks like the
 * drops of the other modules, so that their pages read alike.
 */
const FileDrop = ({ title, hint, onFiles, height = 250, compact, disabled }: FileDropProps) => {
	const inputId = useId()
	const [over, setOver] = useState(false)

	return (
		<Box
			component='label'
			htmlFor={inputId}
			onDragOver={event => {
				event.preventDefault()
				if (!disabled) setOver(true)
			}}
			onDragLeave={() => setOver(false)}
			onDrop={event => {
				event.preventDefault()
				setOver(false)
				if (!disabled) onFiles(Array.from(event.dataTransfer.files))
			}}
			aria-disabled={disabled || undefined}
			sx={{
				display: 'flex',
				flexDirection: compact ? 'row' : 'column',
				alignItems: 'center',
				justifyContent: compact ? 'flex-start' : 'center',
				gap: compact ? 1.75 : 1.25,
				height: compact ? 84 : height,
				flex: 'none',
				px: compact ? 2.5 : 3,
				textAlign: compact ? 'left' : 'center',
				border: '2px dashed',
				borderColor: over ? 'primary.main' : disabled ? '#D5DAE3' : '#B8C2D3',
				borderRadius: '14px',
				bgcolor: theme => (over ? alpha(theme.palette.primary.main, 0.05) : 'background.paper'),
				cursor: disabled ? 'default' : 'pointer',
				color: disabled ? '#8A93A3' : undefined,
				transition: 'border-color 0.2s ease, background-color 0.2s ease',
				'&:hover': disabled ? {} : { borderColor: 'primary.main' },
			}}
		>
			<input
				id={inputId}
				type='file'
				multiple
				hidden
				accept={ACCEPTED_EXTENSIONS.join(',')}
				disabled={disabled}
				onChange={event => {
					onFiles(Array.from(event.target.files ?? []))
					// Cleared, so picking the same file again still fires a change event.
					event.target.value = ''
				}}
			/>
			<Box
				sx={{
					display: 'grid',
					placeItems: 'center',
					flex: 'none',
					width: compact ? 40 : 52,
					height: compact ? 40 : 52,
					borderRadius: '50%',
					bgcolor: disabled ? '#F2F4F7' : '#EEF1F6',
					color: disabled ? 'inherit' : 'primary.main',
				}}
			>
				<FileUploadOutlinedIcon fontSize={compact ? 'small' : 'medium'} />
			</Box>
			{compact ? (
				<Typography component='span' sx={{ fontSize: 13, lineHeight: 1.45 }}>
					<Box component='b' sx={{ fontWeight: 600, color: disabled ? '#5B6576' : 'text.primary' }}>
						{title}
					</Box>
					<br />
					<Box component='span' sx={{ color: disabled ? 'inherit' : 'text.secondary' }}>
						{hint}
					</Box>
				</Typography>
			) : (
				<>
					<Typography sx={{ fontSize: 15, fontWeight: 600 }}>{title}</Typography>
					<Typography variant='body2' sx={{ color: 'text.secondary', lineHeight: 1.5 }}>
						{hint}
					</Typography>
				</>
			)}
		</Box>
	)
}

export default FileDrop
