// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useAuth } from 'react-oidc-context'
import { Route, Routes } from 'react-router-dom'
import { CssBaseline, ThemeProvider } from '@mui/material'
import ImportPage from './features/Import/components/ImportPage'
import ProgressSnackbar from './features/progress/ProgressSnackbar'
import { useMemo } from 'react'
import { createBaseTheme } from './styles/muiThemes'
import './index.css'

/**
 * The module exposed to the host via module federation. Everything above it - the router, the
 * auth provider - is supplied by the host in a deployed environment and by StandaloneApp locally.
 */
function App() {
	const auth = useAuth()
	// In the colours the host sets, read once it has set them.
	const theme = useMemo(() => createBaseTheme(), [])

	return (
		<Routes>
			<Route
				path='/*'
				element={
					<ThemeProvider theme={theme}>
						<CssBaseline />
						<ProgressSnackbar />
						<ImportPage token={auth.user?.access_token} />
					</ThemeProvider>
				}
			/>
		</Routes>
	)
}

export default App
