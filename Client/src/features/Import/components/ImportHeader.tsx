// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useRef } from 'react'
import { Box, Button, Divider, MenuItem, TextField, Typography } from '@mui/material'
import LockOutlinedIcon from '@mui/icons-material/LockOutlined'
import UploadFileOutlinedIcon from '@mui/icons-material/UploadFileOutlined'
import type { UseCase } from '../../../api/importApi'
import { ACCEPTED_EXTENSIONS } from '../files'

interface ImportHeaderProps {
	useCases: UseCase[]
	useCaseId: string
	isLoading: boolean
	error: string | null
	/** No use case is offered because the app is assigned to none. */
	unassigned: boolean
	/** While a batch is imported, the use case stays as it is. */
	disabled: boolean
	onChange: (useCaseId: string) => void
	/** Takes the files chosen with the upload button into the batch. */
	onFiles: (files: File[]) => void
	/** Whether files can be taken now: a use case is chosen and nothing is imported. */
	mayUpload: boolean
}

/**
 * The one bar of the module: its name, the use case everything below belongs to, and the upload,
 * which feeds the same batch as the drop.
 */
const ImportHeader = ({
	useCases,
	useCaseId,
	isLoading,
	error,
	unassigned,
	disabled,
	onChange,
	onFiles,
	mayUpload,
}: ImportHeaderProps) => {
	const upload = useRef<HTMLInputElement>(null)
	const none = !isLoading && !error && useCases.length === 0

	return (
		<Box
			component='header'
			sx={{
				position: 'sticky',
				top: 0,
				zIndex: 2,
				display: 'flex',
				alignItems: 'center',
				gap: 1.5,
				height: 60,
				px: 2,
				bgcolor: 'background.paper',
				borderBottom: 1,
				borderColor: 'divider',
			}}
		>
			<Typography component='span' sx={{ fontSize: 18, fontWeight: 700, whiteSpace: 'nowrap' }}>
				Excel Import
			</Typography>

			<Divider orientation='vertical' flexItem sx={{ my: 2 }} />

			<TextField
				select
				size='small'
				value={useCaseId}
				onChange={event => onChange(event.target.value)}
				disabled={disabled || isLoading || useCases.length === 0}
				error={Boolean(error)}
				slotProps={{
					htmlInput: { 'aria-label': 'Use case' },
					select: {
						displayEmpty: true,
						renderValue: value =>
							value ? (
								(useCases.find(useCase => useCase.id === value)?.name ?? String(value))
							) : (
								<Box component='span' sx={{ color: 'text.secondary', fontWeight: 400 }}>
									{placeholderFor(isLoading, error, useCases.length, unassigned)}
								</Box>
							),
					},
				}}
				sx={{
					width: 260,
					'& .MuiOutlinedInput-root': {
						height: 36,
						borderRadius: '8px',
						fontSize: 14,
						fontWeight: 600,
					},
				}}
			>
				{useCases.map(useCase => (
					<MenuItem key={useCase.id} value={useCase.id} sx={{ display: 'block', maxWidth: 420 }}>
						<Typography sx={{ fontSize: 14, fontWeight: 600 }} noWrap>
							{useCase.name || useCase.id}
						</Typography>
						{useCase.description && (
							<Typography sx={{ fontSize: 12.5, color: 'text.secondary' }} noWrap>
								{useCase.description}
							</Typography>
						)}
					</MenuItem>
				))}
			</TextField>

			<Box sx={{ flex: 1 }} />

			{none ? (
				<Typography
					variant='body2'
					color='text.secondary'
					noWrap
					sx={{ display: 'flex', alignItems: 'center', gap: 0.75 }}
				>
					<LockOutlinedIcon sx={{ fontSize: 16 }} />
					{unassigned ? 'No use case assigned to the app' : 'No use case you may import into'}
				</Typography>
			) : (
				<>
					<input
						ref={upload}
						type='file'
						multiple
						hidden
						accept={ACCEPTED_EXTENSIONS.join(',')}
						onChange={event => {
							onFiles(Array.from(event.target.files ?? []))
							event.target.value = ''
						}}
					/>
					<Button
						variant='contained'
						startIcon={<UploadFileOutlinedIcon />}
						disabled={!mayUpload}
						onClick={() => upload.current?.click()}
						sx={{ whiteSpace: 'nowrap' }}
					>
						Upload spreadsheet
					</Button>
				</>
			)}
		</Box>
	)
}

/** Says why there is nothing to choose, when there is not: an empty field looks broken. */
const placeholderFor = (
	isLoading: boolean,
	error: string | null,
	count: number,
	unassigned: boolean,
) => {
	if (isLoading) return 'Loading use cases…'
	if (error) return 'Use cases could not be loaded'
	if (count === 0 && unassigned) return 'No use case assigned'
	if (count === 0) return 'No use case you may import into'
	return 'Choose a use case'
}

export default ImportHeader
