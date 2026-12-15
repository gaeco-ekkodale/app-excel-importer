// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { Box, ButtonBase, Paper, Typography } from '@mui/material'
import type { ImportSource } from '../../../api/importApi'
import { primaryTint } from '../../../styles/muiThemes'
import { bringsText, formatDate } from '../files'
import KindBadge from './KindBadge'
import BatchStatus from './BatchStatus'

interface SpreadsheetListProps {
	sources: ImportSource[]
	selected?: string
	onSelect: (source: ImportSource) => void
}

/** Name, brings in, last imported - the columns of a list, as every module has them. */
const COLUMNS = { xs: 'minmax(0, 1fr) auto', md: 'minmax(0, 1fr) 230px 150px' }

/**
 * The spreadsheets of the use case, the chosen one marked. A spreadsheet is a thing here, not a
 * one-off action: it keeps its identity, updating it sends the whole new file, and removing it
 * withdraws what it brought in. A batch that is being sent or did not go out is shown on its row.
 */
const SpreadsheetList = ({ sources, selected, onSelect }: SpreadsheetListProps) => (
	<Paper variant='outlined' sx={{ borderRadius: '12px', overflow: 'hidden' }}>
		<Box
			sx={{
				display: 'grid',
				gridTemplateColumns: COLUMNS,
				alignItems: 'baseline',
				gap: 1.5,
				px: 2.25,
				py: 1.25,
				bgcolor: '#FAFBFC',
				borderBottom: 1,
				borderColor: 'divider',
				fontSize: 12,
				fontWeight: 600,
				color: 'text.secondary',
			}}
		>
			<Box sx={{ minWidth: 0 }}>
				<Typography component='span' sx={{ fontSize: 13, fontWeight: 700, color: 'text.primary' }}>
					Spreadsheets
				</Typography>{' '}
				<Typography component='span' sx={{ fontSize: 12, color: 'text.secondary' }}>
					· each row becomes instances
				</Typography>
			</Box>
			<Box component='span' sx={{ display: { xs: 'none', md: 'block' } }}>
				Brings in
			</Box>
			<span>Last imported</span>
		</Box>
		<Box component='ul' sx={{ m: 0, p: 0, listStyle: 'none' }}>
			{sources.map(source => {
				const chosen = selected === source.id
				return (
					<Box
						component='li'
						key={source.id}
						sx={{ '&:not(:last-of-type)': { borderBottom: 1, borderColor: '#EEF1F6' } }}
					>
						<ButtonBase
							onClick={() => onSelect(source)}
							aria-current={chosen ? 'true' : undefined}
							sx={theme => ({
								width: '100%',
								display: 'grid',
								gridTemplateColumns: COLUMNS,
								alignItems: 'center',
								gap: 1.5,
								textAlign: 'left',
								px: 2.25,
								py: 1.75,
								bgcolor: chosen ? primaryTint(theme) : undefined,
								boxShadow: chosen ? `inset 3px 0 0 ${theme.palette.primary.main}` : undefined,
								'&:hover': { bgcolor: chosen ? primaryTint(theme) : 'action.hover' },
							})}
						>
							<Box sx={{ display: 'flex', alignItems: 'center', gap: 1.5, minWidth: 0 }}>
								<KindBadge kind='spreadsheet' />
								<Box sx={{ minWidth: 0 }}>
									<Typography
										sx={{ fontSize: 14, fontWeight: 600 }}
										noWrap
										title={source.fileName || source.id}
									>
										{source.fileName || source.id}
									</Typography>
									<Typography variant='caption' color='text.secondary' noWrap component='div'>
										Mapping {source.mappingFileName || 'not recorded'}
										{source.sheetName ? ` · sheet ${source.sheetName}` : ''}
									</Typography>
									<Typography
										variant='caption'
										color='text.secondary'
										noWrap
										component='div'
										sx={{ display: { md: 'none' } }}
									>
										{bringsText(source)}
									</Typography>
									<BatchStatus batch={source.batch} />
								</Box>
							</Box>
							<Typography
								variant='body2'
								sx={{ display: { xs: 'none', md: 'block' }, color: '#3D4757' }}
								noWrap
							>
								{bringsText(source)}
							</Typography>
							<Typography variant='body2' sx={{ color: '#3D4757', whiteSpace: 'nowrap' }}>
								{formatDate(source.updatedAt)}
							</Typography>
						</ButtonBase>
					</Box>
				)
			})}
		</Box>
	</Paper>
)

export default SpreadsheetList
