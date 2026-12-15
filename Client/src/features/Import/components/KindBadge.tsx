// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { Box } from '@mui/material'
import { alpha } from '@mui/material/styles'
import type { FileKind } from '../files'

/**
 * A spreadsheet or a mapping at a glance: XLS in the host's primary colour, MAP in its secondary;
 * greyed for a file left out.
 */
const KindBadge = ({ kind, size = 36, dim }: { kind: FileKind; size?: number; dim?: boolean }) => (
	<Box
		aria-hidden
		sx={theme => {
			const colour = dim
				? '#8A93A3'
				: kind === 'spreadsheet'
					? theme.palette.primary.main
					: theme.palette.secondary.dark
			return {
				width: size,
				height: size,
				flex: 'none',
				display: 'grid',
				placeItems: 'center',
				borderRadius: 2,
				bgcolor: dim ? '#F2F4F7' : alpha(colour, 0.1),
				color: colour,
				fontSize: size < 36 ? 10.5 : 11,
				fontWeight: 700,
			}
		}}
	>
		{kind === 'spreadsheet' ? 'XLS' : 'MAP'}
	</Box>
)

export default KindBadge
