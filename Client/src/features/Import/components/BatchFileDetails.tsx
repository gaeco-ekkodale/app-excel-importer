// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import type { ReactNode } from 'react'
import {
	Box,
	Button,
	Checkbox,
	FormControlLabel,
	MenuItem,
	Paper,
	TextField,
	Typography,
} from '@mui/material'
import FileUploadOutlinedIcon from '@mui/icons-material/FileUploadOutlined'
import ReplayIcon from '@mui/icons-material/Replay'
import { findingsOf, issueText, KEPT, linesText, type BatchLine, type ClassFinding } from '../batch'
import { classLabel, counted, KIND_LABEL } from '../files'

const TEXT = '#3D4757'
const MUTED = '#5B6576'
const WARNING = '#8A4B00'
const ERROR = '#A3271F'

/** The most withdrawn instances listed by name. */
const LISTED = 50

const Figure = ({ value, label, colour }: { value: string; label: string; colour?: string }) => (
	<Box sx={{ px: 1, py: 1, borderRadius: '10px', bgcolor: '#F5F7FA', minWidth: 0 }}>
		<Typography
			sx={{ fontSize: 17, fontWeight: 700, color: colour ?? 'text.primary', lineHeight: 1.25 }}
		>
			{value}
		</Typography>
		<Typography sx={{ fontSize: 11.5, color: MUTED, mt: 0.25, lineHeight: 1.3 }}>
			{label}
		</Typography>
	</Box>
)

const Note = ({ tone, children }: { tone: 'warning' | 'error' | 'info'; children: ReactNode }) => (
	<Box
		sx={{
			border: 1,
			borderColor: tone === 'error' ? '#F1C9C4' : tone === 'warning' ? '#F3DDB8' : 'divider',
			bgcolor: tone === 'error' ? '#FDF6F5' : tone === 'warning' ? '#FFF8EC' : '#FAFBFC',
			borderRadius: '10px',
			px: 1.5,
			py: 1.25,
			fontSize: 12.5,
			lineHeight: 1.5,
			color: TEXT,
		}}
	>
		{children}
	</Box>
)

const FINDING_CHIP = {
	ok: { label: 'OK', bgcolor: '#E8F2EC', color: '#1E6B45' },
	check: { label: 'Check', bgcolor: '#FFF1DD', color: WARNING },
	skipped: { label: 'Skipped', bgcolor: '#FBE7E5', color: ERROR },
} as const

/** How one class of the mapping fares in the sheet. */
const Finding = ({ finding }: { finding: ClassFinding }) => {
	const columns =
		finding.columnCount === undefined
			? undefined
			: finding.columnsFound === finding.columnCount
				? `all ${finding.columnCount} columns found`
				: `${finding.columnsFound} of ${finding.columnCount} columns found`
	return (
		<Box
			component='li'
			sx={{
				py: 0.875,
				borderBottom: 1,
				borderColor: '#EEF1F6',
				display: 'flex',
				flexDirection: 'column',
				gap: 0.5,
			}}
		>
			<Box sx={{ display: 'flex', alignItems: 'center', gap: 1, fontSize: 12.5 }}>
				<Box
					component='span'
					sx={{
						fontSize: 11,
						fontWeight: 600,
						px: 1,
						py: 0.25,
						borderRadius: '10px',
						minWidth: 58,
						textAlign: 'center',
						...FINDING_CHIP[finding.state],
					}}
				>
					{FINDING_CHIP[finding.state].label}
				</Box>
				<Box component='span' sx={{ fontWeight: 600, whiteSpace: 'nowrap' }}>
					{finding.name}
				</Box>
				<Box
					component='span'
					sx={{
						color: MUTED,
						flex: 1,
						minWidth: 0,
						whiteSpace: 'nowrap',
						overflow: 'hidden',
						textOverflow: 'ellipsis',
					}}
				>
					{finding.source && `from ${finding.source}`}
				</Box>
				<Box component='span' sx={{ fontWeight: 600, whiteSpace: 'nowrap' }}>
					{finding.instances === undefined ? '-' : counted(finding.instances, 'instance')}
				</Box>
			</Box>
			{finding.identifierColumn && (
				<Typography sx={{ fontSize: 12, color: MUTED }}>
					ID from column{' '}
					<Box component='b' sx={{ fontWeight: 600, color: TEXT }}>
						{finding.identifierColumn}
					</Box>
					{columns && ` · ${columns}`}
				</Typography>
			)}
			{finding.issues.map(issue => (
				<Typography
					key={issue.message}
					title={issue.message}
					sx={{
						fontSize: 12,
						lineHeight: 1.45,
						color: '#6B3A00',
						bgcolor: '#FFF6E8',
						borderRadius: '6px',
						px: 1,
						py: 0.5,
					}}
				>
					{issueText(issue)}
				</Typography>
			))}
			{finding.rowsWithoutIdentifier > 0 && (
				<Typography
					sx={{
						fontSize: 12,
						lineHeight: 1.45,
						color: '#6B3A00',
						bgcolor: '#FFF6E8',
						borderRadius: '6px',
						px: 1,
						py: 0.5,
					}}
				>
					{counted(finding.rowsWithoutIdentifier, 'row has', 'rows have')} no value in "
					{finding.identifierColumn}" and give no {finding.name}.
				</Typography>
			)}
		</Box>
	)
}

/** What importing a checked spreadsheet would change in the use case. */
const Changes = ({
	line,
	useCaseName,
	onKeepMissing,
}: {
	line: BatchLine
	useCaseName: string
	onKeepMissing: (keep: boolean) => void
}) => {
	const check = line.check
	if (!check) return null
	const update = Boolean(line.target)
	const keep = Boolean(line.file.keepMissing)
	const removed = keep ? 0 : check.removedCount
	return (
		<>
			<Box
				sx={{
					display: 'grid',
					gridTemplateColumns: `repeat(${update ? 4 : 3}, minmax(0, 1fr))`,
					gap: 0.75,
				}}
			>
				<Figure
					value={`+${check.addedCount.toLocaleString()}`}
					label='new'
					colour='#1E6B45'
				/>
				<Figure value={check.updatedCount.toLocaleString()} label='updated' />
				<Figure value={check.unchangedCount.toLocaleString()} label='unchanged' />
				{update && (
					<Figure
						value={`−${removed.toLocaleString()}`}
						label='withdrawn'
						colour={removed > 0 ? ERROR : undefined}
					/>
				)}
			</Box>
			<Typography sx={{ fontSize: 12.5, color: MUTED, lineHeight: 1.5 }}>
				{counted(check.relationCount, 'relation')} between them, from the ontology
				{update
					? `: ${check.relationsAddedCount.toLocaleString()} new, ${(keep ? 0 : check.relationsRemovedCount).toLocaleString()} withdrawn.`
					: '.'}{' '}
				Counted against what the event router last took over from this spreadsheet; only what
				changed is sent.
				{check.processedRowCount > check.importedRowCount &&
					` ${counted(check.processedRowCount - check.importedRowCount, 'row gives', 'rows give')} no instance at all.`}
			</Typography>
			{update && check.removedCount > 0 && (
				<Box>
					<Typography sx={{ fontSize: 13, fontWeight: 600, color: keep ? MUTED : ERROR }}>
						{keep
							? 'Kept: no longer in the file'
							: `Withdrawn from ${useCaseName}: no longer in the file`}
					</Typography>
					<Box
						component='ul'
						sx={{
							m: 0,
							mt: 0.5,
							p: 0,
							listStyle: 'none',
							maxHeight: 200,
							overflowY: 'auto',
							opacity: keep ? 0.55 : 1,
						}}
					>
						{check.removed.slice(0, LISTED).map(node => (
							<Box
								component='li'
								key={`${node.classificationIdentifier}|${node.sourceId}`}
								sx={{
									display: 'grid',
									gridTemplateColumns: '120px minmax(0, 1fr)',
									gap: 1,
									py: 0.5,
									borderBottom: 1,
									borderColor: '#EEF1F6',
									fontSize: 12.5,
								}}
							>
								<Box component='span' sx={{ color: MUTED }}>
									{classLabel(node.classificationIdentifier)}
								</Box>
								<Box
									component='span'
									sx={{
										fontWeight: 500,
										overflow: 'hidden',
										textOverflow: 'ellipsis',
										whiteSpace: 'nowrap',
									}}
								>
									{node.sourceId}
								</Box>
							</Box>
						))}
					</Box>
					{check.removedCount > Math.min(check.removed.length, LISTED) && (
						<Typography sx={{ fontSize: 12, color: MUTED, pt: 0.5 }}>
							and {(check.removedCount - Math.min(check.removed.length, LISTED)).toLocaleString()}{' '}
							more
						</Typography>
					)}
					<FormControlLabel
						control={
							<Checkbox
								size='small'
								checked={keep}
								onChange={event => onKeepMissing(event.target.checked)}
							/>
						}
						label='Keep them instead - only add and update'
						slotProps={{ typography: { sx: { fontSize: 13 } } }}
						sx={{ mt: 0.25 }}
					/>
				</Box>
			)}
		</>
	)
}

interface BatchFileDetailsProps {
	line: BatchLine
	lines: BatchLine[]
	useCaseName: string
	onRetry: () => void
	onMapping: (mapping: string) => void
	onSheet: (sheet: string) => void
	onKeepMissing: (keep: boolean) => void
}

/** The chosen line of the batch: what the file would change, or why it cannot be imported. */
const BatchFileDetails = ({
	line,
	lines,
	useCaseName,
	onRetry,
	onMapping,
	onSheet,
	onKeepMissing,
}: BatchFileDetailsProps) => {
	const kind = KIND_LABEL[line.file.kind]
	const leftOut = line.state === 'left-out'
	const spreadsheet = line.file.kind === 'spreadsheet'
	const others = lines.filter(
		other =>
			other !== line &&
			other.file.kind === 'spreadsheet' &&
			(other.state === 'ready' || other.state === 'note'),
	).length
	const status =
		line.state === 'checking'
			? 'BEING CHECKED'
			: leftOut
				? line.error
					? 'NOT CHECKED'
					: "CAN'T BE IMPORTED"
				: 'NOT IMPORTED YET'
	const how =
		line.target?.by === 'file name'
			? 'imported under the same file name before'
			: line.target?.by === 'update'
				? 'chosen with Update'
				: 'as chosen'
	const mappings = lines.filter(other => other.file.kind === 'mapping')
	const options = [
		...(line.target?.source.hasMapping
			? [
					{
						value: KEPT,
						label: `${line.target.source.mappingFileName || 'The mapping'} · kept from last time`,
					},
				]
			: []),
		...mappings.map(other => ({
			value: other.file.key,
			label: `${other.file.file.name} · line ${other.n}`,
		})),
	]
	const mappingValue = line.mapping ? (line.mapping.kind === 'kept' ? KEPT : line.mapping.key) : ''
	const sheets = line.check?.sheets ?? []
	const users = lines.filter(other => line.usedBy.includes(other.n))
	const twin = line.target
		? lines.find(
				other =>
					other.n < line.n &&
					other.target?.source.id === line.target?.source.id &&
					other.state !== 'left-out',
			)
		: undefined

	return (
		<Paper
			component='section'
			aria-label='Chosen file'
			variant='outlined'
			sx={{
				borderRadius: '12px',
				px: 2.5,
				py: 2.25,
				display: 'flex',
				flexDirection: 'column',
				gap: 1.5,
			}}
		>
			<Box>
				<Typography
					sx={{
						fontSize: 11.5,
						fontWeight: 600,
						letterSpacing: '0.6px',
						color: leftOut ? ERROR : MUTED,
					}}
				>
					{kind.toUpperCase()} · {spreadsheet ? status : 'NOT IMPORTED YET'}
				</Typography>
				<Typography
					component='h2'
					sx={{ fontSize: 17, fontWeight: 700, mt: 0.25, overflowWrap: 'anywhere' }}
				>
					{line.file.file.name}
				</Typography>
				<Typography sx={{ fontSize: 13, color: TEXT, mt: 0.75, lineHeight: 1.45 }}>
					{!spreadsheet ? (
						users.length > 0 ? (
							<>
								The spreadsheet{line.usedBy.length === 1 ? ' of' : 's of'} {linesText(line.usedBy)}{' '}
								{line.usedBy.length === 1 ? 'is' : 'are'} read with it. It is kept with each and
								applied again on its next update.
							</>
						) : (
							'No spreadsheet of the batch is read with it. Choose it as the mapping of a spreadsheet, or remove it.'
						)
					) : line.state === 'checking' ? (
						line.sent !== undefined ? (
							`Sent for the check: ${line.sub}.`
						) : (
							'The server reads it as the import would, without changing anything.'
						)
					) : line.error ? (
						<>The server could not check it: {line.error}</>
					) : leftOut && line.tone === 'error' ? (
						<>
							Nothing of it is imported.{' '}
							{others > 0 &&
								`The other ${counted(others, 'spreadsheet')} can be imported without it.`}
						</>
					) : line.target ? (
						<>
							Updates{' '}
							<Box component='b' sx={{ fontWeight: 600 }}>
								{line.target.source.fileName}
							</Box>
							, {how}. Rows are matched by their ID: new rows are added, changed cells updated, emptied
							cells cleared, and what it brought in before but the file no longer has is withdrawn.
						</>
					) : (
						`A new spreadsheet in ${useCaseName}. A row whose ID is already in the use case names that instance; nothing is withdrawn.`
					)}
				</Typography>
			</Box>

			{line.error && (
				<Button
					variant='outlined'
					startIcon={<ReplayIcon />}
					onClick={onRetry}
					sx={{ alignSelf: 'flex-start' }}
				>
					Try again
				</Button>
			)}

			{spreadsheet && (options.length > 1 || !line.mapping) && options.length > 0 && (
				<TextField
					select
					size='small'
					label='Mapping'
					value={mappingValue}
					onChange={event => onMapping(event.target.value)}
				>
					{options.map(option => (
						<MenuItem key={option.value} value={option.value}>
							{option.label}
						</MenuItem>
					))}
				</TextField>
			)}

			{sheets.length > 1 && (
				<TextField
					select
					size='small'
					label='Worksheet'
					value={line.check?.sheet ?? ''}
					onChange={event => onSheet(event.target.value)}
				>
					{sheets.map(sheet => (
						<MenuItem key={sheet} value={sheet}>
							{sheet}
						</MenuItem>
					))}
				</TextField>
			)}

			{leftOut &&
				line.issues.map((issue, index) => (
					<Box
						key={index}
						sx={{
							border: 1,
							borderColor: '#F1C9C4',
							bgcolor: '#FDF6F5',
							borderRadius: '10px',
							px: 1.5,
							py: 1.25,
							display: 'flex',
							flexDirection: 'column',
							gap: 0.375,
						}}
					>
						<Typography sx={{ fontSize: 12, fontWeight: 600, color: ERROR }}>
							{issue.where}
						</Typography>
						<Typography sx={{ fontSize: 13, lineHeight: 1.45 }}>{issue.what}</Typography>
						<Typography sx={{ fontSize: 12.5, color: MUTED, lineHeight: 1.45 }}>
							{issue.fix}
						</Typography>
					</Box>
				))}

			{twin && (
				<Note tone='warning'>
					Line {twin.n} updates {line.target?.source.fileName} as well. Both are imported, this one
					after it, so its values count.
				</Note>
			)}

			{!leftOut && line.check && (
				<Changes line={line} useCaseName={useCaseName} onKeepMissing={onKeepMissing} />
			)}

			{line.check && !(leftOut && line.issues.length > 0) && (
				<Box>
					<Typography sx={{ fontSize: 13, fontWeight: 600 }}>
						What the mapping finds in{' '}
						{line.check.sheets.length > 1 ? 'the sheet' : `sheet ${line.check.sheet}`}
					</Typography>
					<Typography sx={{ fontSize: 12, color: MUTED }}>
						{counted(line.check.processedRowCount, 'row')} · mapping {line.check.mappingFileName}
					</Typography>
					<Box
						component='ul'
						sx={{ m: 0, mt: 0.5, p: 0, listStyle: 'none', maxHeight: 320, overflowY: 'auto' }}
					>
						{findingsOf(line.check).map(finding => (
							<Finding key={`${finding.source ?? ''}|${finding.name}`} finding={finding} />
						))}
					</Box>
				</Box>
			)}

			{spreadsheet && leftOut && line.tone === 'error' && (
				<Box
					sx={{
						display: 'flex',
						gap: 1.25,
						alignItems: 'flex-start',
						fontSize: 12.5,
						lineHeight: 1.5,
						color: TEXT,
					}}
				>
					<FileUploadOutlinedIcon sx={{ fontSize: 16, mt: '2px', color: 'primary.main' }} />
					<span>
						{line.mapping
							? `Drop the ${line.error ? 'file again' : 'fixed file'}: a file named ${line.file.file.name} takes this line and is checked again.`
							: 'Drop its mapping (.mapping): it is taken for this line when it is the only one, or is named like the spreadsheet.'}
					</span>
				</Box>
			)}
		</Paper>
	)
}

export default BatchFileDetails
