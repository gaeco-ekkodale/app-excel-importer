// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { Alert, Box, Button, CircularProgress, Paper, Typography } from '@mui/material'
import { useMemo, useState } from 'react'
import type { ImportSource } from '../../../api/importApi'
import { importActivities } from '../../ConsumptionProgress/progressActivities'
import { useImportProgress } from '../../ConsumptionProgress/useImportProgress'
import { notify } from '../../progress/progressBoard'
import ProgressSnackbar from '../../progress/ProgressSnackbar'
import Tour from '../../tour/Tour'
import { TOUR_KEY, TOUR_MODULE_NAME, TOUR_PANELS } from '../../tour/tourContent'
import { counted, KIND_EXTENSIONS, KIND_LABEL, type FileKind } from '../files'
import { useBatch } from '../hooks/useBatch'
import { useImportSources } from '../hooks/useImportSources'
import { useUseCases } from '../hooks/useUseCases'
import BatchCard from './BatchCard'
import BatchFileDetails from './BatchFileDetails'
import FileDrop from './FileDrop'
import ImportHeader from './ImportHeader'
import KindBadge from './KindBadge'
import RemoveDialog from './RemoveDialog'
import SpreadsheetDetails from './SpreadsheetDetails'
import SpreadsheetList from './SpreadsheetList'

interface ImportPageProps {
	/** Access token of the signed-in user, forwarded to the import endpoint. */
	token?: string
}

/** What an empty use case asks for. */
const KINDS: { kind: FileKind; text: string }[] = [
	{
		kind: 'spreadsheet',
		text: 'Column names in the first row, one row per entry below. Each row becomes instances.',
	},
	{
		kind: 'mapping',
		text: 'Which column identifies a row, which class it becomes and which column is which property.',
	},
]

const ChooseFiles = () => (
	<Box
		component='span'
		sx={{ color: 'primary.main', fontWeight: 600, textDecoration: 'underline' }}
	>
		choose files
	</Box>
)

/** The use case chosen last, offered again on the next visit. A convenience only. */
const USE_CASE_KEY = 'excelimport.useCaseId'

const storedUseCase = () => {
	try {
		return localStorage.getItem(USE_CASE_KEY) ?? ''
	} catch {
		return ''
	}
}

/** What is chosen on the right: a line of the batch or a spreadsheet of the list. */
type Chosen = { line: string } | { source: string }

/**
 * The module on one page: the spreadsheets of a use case, one drop for spreadsheets and their
 * mappings, the dropped files as one batch, and the chosen spreadsheet or file beside them.
 * Nothing in the use case changes before the batch is imported; it shows only what this module
 * holds.
 */
const ImportPage = ({ token }: ImportPageProps) => {
	const [useCaseId, setUseCaseId] = useState(storedUseCase)
	const [chosen, setChosen] = useState<Chosen>()
	const [removing, setRemoving] = useState<ImportSource | null>(null)

	const {
		useCases,
		isLoading: isLoadingUseCases,
		error: useCaseError,
		unassigned,
		reload: reloadUseCases,
	} = useUseCases(token)
	const {
		sources,
		isLoading: isLoadingSources,
		error: sourceError,
		refresh: refreshSources,
		remove: removeSource,
	} = useImportSources(useCaseId, token)
	const progress = useImportProgress(() => void refreshSources(), reloadUseCases)
	const context = useMemo(
		() => ({ sources, loaded: !isLoadingSources && !sourceError }),
		[sources, isLoadingSources, sourceError],
	)
	const batch = useBatch({
		useCaseId,
		token,
		context,
		track: progress.track,
		onIgnoredAlone: ignored =>
			notify({
				severity: 'warning',
				title:
					ignored.length === 1
						? `${ignored[0].name} is ignored: ${ignored[0].why}.`
						: `${ignored.map(file => file.name).join(', ')} are ignored: no spreadsheet (.xlsx) or mapping (.mapping).`,
			}),
		onImported: () => void refreshSources(),
	})

	// A use case stored on an earlier visit that is gone since is not offered.
	if (
		useCaseId &&
		!isLoadingUseCases &&
		!useCaseError &&
		!useCases.some(useCase => useCase.id === useCaseId)
	) {
		setUseCaseId('')
	}

	const useCase = useCases.find(entry => entry.id === useCaseId)
	const useCaseName = useCase?.name || 'the use case'
	const open = batch.phase === 'open' && batch.lines.length > 0
	const running = batch.phase === 'importing'
	const shown = batch.files.length > 0
	const chosenLine =
		open && chosen && 'line' in chosen
			? batch.lines.find(line => line.file.key === chosen.line)
			: undefined
	const chosenSource =
		chosen && 'source' in chosen ? sources.find(source => source.id === chosen.source) : undefined
	const selectedSource = chosenLine ? undefined : (chosenSource ?? (shown ? undefined : sources[0]))
	const listed = Boolean(useCaseId) && !isLoadingSources && !sourceError
	const empty = listed && sources.length === 0
	const noUseCase = !isLoadingUseCases && !useCaseError && useCases.length === 0

	const changeUseCase = (next: string) => {
		setUseCaseId(next)
		try {
			localStorage.setItem(USE_CASE_KEY, next)
		} catch {
			// Remembering the choice is a convenience; without storage it is simply not kept.
		}
		// The files were dropped for the old use case.
		batch.close()
		setChosen(undefined)
	}

	const take = (files: File[], how: { dropped?: boolean; replacing?: ImportSource } = {}) => {
		const keys = batch.add(files, how)
		// A new batch, or a file for Update, shows its first line beside the list.
		if (keys.length > 0 && (!chosenLine || how.replacing)) setChosen({ line: keys[0] })
	}

	const streams = progress.current
	const activities = useMemo(
		() => importActivities(streams, id => sources.find(source => source.id === id)?.fileName),
		[streams, sources],
	)

	const drop = Boolean(useCaseId) && !(empty && !shown) && (
		<FileDrop
			title={
				running
					? 'Importing'
					: open
						? 'Drop more to add them'
						: 'Drop spreadsheets and their mappings'
			}
			hint={
				running ? (
					'Drop more files when it is done.'
				) : open ? (
					'A file with a name already listed takes its line.'
				) : (
					<>
						As many as you like, together. Or <ChooseFiles />.
						<br />
						Nothing changes before you import.
					</>
				)
			}
			compact={shown}
			height={190}
			onFiles={files => take(files, { dropped: true })}
			disabled={!listed || running}
		/>
	)

	return (
		<Box sx={{ minHeight: '100%', bgcolor: 'background.default' }}>
			<ImportHeader
				useCases={useCases}
				useCaseId={useCaseId}
				isLoading={isLoadingUseCases}
				error={useCaseError}
				unassigned={unassigned}
				disabled={running}
				onChange={changeUseCase}
				onFiles={files => take(files)}
				mayUpload={listed && !running}
			/>

			{!useCaseId ? (
				<Box sx={{ maxWidth: 560, mx: 'auto', mt: 10, textAlign: 'center', px: 2 }}>
					<Typography component='h1' sx={{ fontSize: 20, fontWeight: 700 }}>
						{noUseCase ? 'No use case to import into' : 'Choose a use case'}
					</Typography>
					<Typography variant='body2' sx={{ color: 'text.secondary', mt: 1, lineHeight: 1.6 }}>
						{!noUseCase
							? 'A spreadsheet is imported into one use case. Choose it at the top, then drop the spreadsheets and their mappings.'
							: unassigned
								? 'The app is assigned to no use case yet. An administrator assigns use cases to the Excel Import app in PlatformConfig; they are then offered at the top.'
								: 'An import needs the right to write in a use case. Once you have it, the use case is offered at the top.'}
					</Typography>
				</Box>
			) : (
				<Box
					sx={{
						maxWidth: 1360,
						mx: 'auto',
						px: { xs: 2, md: 5 },
						py: 3.5,
						display: 'grid',
						gridTemplateColumns: {
							xs: '1fr',
							lg: drop || selectedSource || chosenLine ? 'minmax(0, 1fr) 380px' : '1fr',
						},
						gap: 4,
						alignItems: 'start',
					}}
				>
					<Box sx={{ display: 'flex', flexDirection: 'column', gap: 2, minWidth: 0 }}>
						<Box sx={{ display: 'flex', alignItems: 'baseline', gap: 1.5 }}>
							<Typography component='h1' sx={{ fontSize: 22, fontWeight: 700 }}>
								{empty && !shown
									? `Bring spreadsheets into ${useCaseName}`
									: `Spreadsheets in ${useCaseName}`}
							</Typography>
							{listed && !empty && (
								<Typography variant='body2' color='text.secondary'>
									{counted(sources.length, 'spreadsheet')}
								</Typography>
							)}
						</Box>
						{!shown && (
							<Typography
								variant='body2'
								sx={{ color: '#3D4757', maxWidth: 760, lineHeight: 1.55 }}
							>
								{empty
									? 'Each row of a spreadsheet becomes instances of the classes its mapping names. Nothing is imported into this use case yet.'
									: 'Each spreadsheet keeps its identity in the use case. Updating it sends the whole new file, which replaces what it sent before; removing it withdraws what it brought in. The event router applies each as a whole, or not at all.'}
							</Typography>
						)}

						{shown && (
							<BatchCard
								batch={batch}
								useCaseId={useCaseId}
								useCaseName={useCaseName}
								sources={sources}
								selected={chosenLine?.file.key}
								onSelect={key => setChosen({ line: key })}
							/>
						)}

						{isLoadingSources ? (
							<Box sx={{ display: 'flex', justifyContent: 'center', py: 8 }}>
								<CircularProgress />
							</Box>
						) : sourceError ? (
							<Alert
								severity='warning'
								action={
									<Button color='inherit' size='small' onClick={() => void refreshSources()}>
										Retry
									</Button>
								}
							>
								{sourceError} Without them a file cannot be checked, as it could be a newer version
								of one of them.
							</Alert>
						) : empty && !shown ? (
							<>
								<FileDrop
									title='Drop the spreadsheets and their mappings together'
									hint={
										<>
											Each spreadsheet is read with the mapping named like it, or with the only one
											dropped. Or <ChooseFiles />. Nothing changes before you import.
										</>
									}
									onFiles={files => take(files, { dropped: true })}
								/>
								<Box
									sx={{
										display: 'grid',
										gridTemplateColumns: { xs: '1fr', sm: '1fr 1fr' },
										gap: 1.75,
									}}
								>
									{KINDS.map(step => (
										<Paper
											key={step.kind}
											variant='outlined'
											sx={{ display: 'flex', gap: 1.5, px: 2, py: 1.75, borderRadius: '10px' }}
										>
											<KindBadge kind={step.kind} />
											<Box>
												<Typography sx={{ fontSize: 14, fontWeight: 600 }}>
													{KIND_LABEL[step.kind]}{' '}
													<Box
														component='span'
														sx={{ fontWeight: 400, color: 'text.secondary', fontSize: 12.5 }}
													>
														· {KIND_EXTENSIONS[step.kind][0]}
													</Box>
												</Typography>
												<Typography
													sx={{ fontSize: 12.5, color: '#3D4757', lineHeight: 1.45, mt: 0.375 }}
												>
													{step.text}
												</Typography>
											</Box>
										</Paper>
									))}
								</Box>
							</>
						) : (
							!empty && (
								<SpreadsheetList
									sources={sources}
									selected={selectedSource?.id}
									onSelect={source => setChosen({ source: source.id })}
								/>
							)
						)}
					</Box>

					{(drop || selectedSource || chosenLine) && (
						<Box
							sx={{
								display: 'flex',
								flexDirection: 'column',
								gap: 2,
								position: { lg: 'sticky' },
								top: { lg: 76 },
							}}
						>
							{drop}
							{chosenLine ? (
								<BatchFileDetails
									line={chosenLine}
									lines={batch.lines}
									useCaseName={useCaseName}
									onRetry={() => batch.retry(chosenLine.file.key)}
									onMapping={mapping => batch.chooseMapping(chosenLine.file.key, mapping)}
									onSheet={sheet => batch.chooseSheet(chosenLine.file.key, sheet)}
									onKeepMissing={keep => batch.keepMissing(chosenLine.file.key, keep)}
								/>
							) : (
								selectedSource && (
									<SpreadsheetDetails
										source={selectedSource}
										mayChange={!running}
										onUpdate={(source, files) => take(files, { replacing: source })}
										onRemove={setRemoving}
									/>
								)
							)}
						</Box>
					)}
				</Box>
			)}

			<RemoveDialog
				token={token}
				source={removing}
				onCancel={() => setRemoving(null)}
				onConfirm={source => {
					setRemoving(null)
					setChosen(undefined)
					void removeSource(source)
				}}
			/>

			<ProgressSnackbar activities={activities} />

			<Tour tourKey={TOUR_KEY} moduleName={TOUR_MODULE_NAME} panels={TOUR_PANELS} />
		</Box>
	)
}

export default ImportPage
