// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { Avatar } from '@mui/material'
import React from 'react'
import { Link } from 'react-router-dom'
import Apps from '@mui/icons-material/Apps'

/**
 * MockHostNavigation - simulated host application navigation bar.
 *
 * Stands in for the bar the host application supplies in a deployed environment; it exists only
 * so the standalone version looks like the embedded one.
 */
const MockHostNavigation: React.FC = () => {
	return (
		<nav className='sticky top-0 h-16 w-full bg-gray-400 text-light' role='navigation'>
			<div className='flex h-full items-center justify-between'>
				<Link className='flex items-center gap-4 p-2' to={'/'}>
					<img src='/excel-importer.svg' alt='Logo' className='w-10' />
					Plugin Demo
				</Link>
				<div className='flex items-center gap-4 p-2'>
					<Apps sx={{ color: 'Background' }} />
					<Avatar>EI</Avatar>
				</div>
			</div>
		</nav>
	)
}

export default MockHostNavigation
