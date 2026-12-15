// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { UserManager, WebStorageStateStore } from 'oidc-client-ts'
import React, { useEffect, useRef } from 'react'
import { AuthProvider, useAuth } from 'react-oidc-context'
import { BrowserRouter, Route, Routes } from 'react-router-dom'
import App from './App'
import MockHostNavigation from './components/MockHostNavigation'

// Set to false to run against a backend that is not secured by Keycloak.
const test_with_auth = true

/**
 * StandaloneApp - entry point for running this microfrontend on its own.
 *
 * It supplies what the host application provides in a deployed environment: OIDC authentication,
 * the router, the mount path and a stand-in navigation bar. It is NOT exposed via module
 * federation, so nothing in here ships to the host.
 */

// Configuration of the OIDC UserManager for authentication
const userManager = new UserManager({
	// Keycloak authentication server URL
	authority: import.meta.env.VITE_KEYCLOAK_AUTHORITY,

	// Client ID for authentication
	client_id: import.meta.env.VITE_KEYCLOAK_CLIENT_ID,

	// Requested permissions
	scope: 'groups openid profile email',

	// URL the user is redirected to after a successful login
	redirect_uri: `${window.location.origin}/${import.meta.env.VITE_MOUNT_PATH}`,

	// URL the user is redirected to after logout
	post_logout_redirect_uri: window.location.origin,

	// Storage location for authentication data
	userStore: new WebStorageStateStore({ store: window.sessionStorage }),

	// Enable session monitoring
	monitorSession: true,
})

/**
 * AuthenticatedApp - renders the module only once the user is signed in, and redirects to the
 * login when they are not.
 */
const AuthenticatedApp = () => {
	const auth = useAuth()
	// A ref rather than state: it only guards against a second redirect and is never rendered.
	const hasTriedSignin = useRef(false)

	useEffect(() => {
		if (
			test_with_auth &&
			!(auth.isAuthenticated || auth.activeNavigator || auth.isLoading || hasTriedSignin.current)
		) {
			auth.signinRedirect()
			hasTriedSignin.current = true
		}
	}, [auth.isAuthenticated, auth.activeNavigator, auth.isLoading, auth])

	return (
		<Routes>
			{/* Root path, pointing at the plugin mount path */}
			<Route
				path='/'
				element={
					<MockHostLayout>
						<div className='flex h-64 items-center justify-center'>
							<div className='text-center'>
								<h2 className='mb-4 text-2xl font-semibold'>Excel Importer</h2>
								<p className='mb-4 text-gray-600'>
									You are viewing the standalone version of the plugin.
								</p>
								<a
									href={`/${import.meta.env.VITE_MOUNT_PATH}`}
									className='rounded bg-blue-600 px-4 py-2 text-white hover:bg-blue-700'
								>
									Go to Plugin
								</a>
							</div>
						</div>
					</MockHostLayout>
				}
			/>

			{/*
				Main route for the plugin
				- path: uses the configured mount path environment variable
				- the * forwards all sub-routes
			*/}
			<Route
				path={`/${import.meta.env.VITE_MOUNT_PATH}/*`}
				element={
					(auth.isAuthenticated && auth.user?.access_token) || !test_with_auth ? (
						<MockHostLayout>
							<App />
						</MockHostLayout>
					) : (
						<div className='flex h-64 items-center justify-center'>
							<div className='text-center'>
								<div
									className='spinner-border inline-block h-8 w-8 animate-spin rounded-full border-4 border-blue-500 border-r-transparent'
									role='status'
								></div>
								<h2 className='mt-4 text-xl font-semibold'>Loading...</h2>
								<p className='text-gray-500'>Authenticating user...</p>
							</div>
						</div>
					)
				}
			/>
		</Routes>
	)
}

const StandaloneApp = () => {
	return (
		<BrowserRouter>
			<AuthProvider
				userManager={userManager}
				onSigninCallback={() => {
					window.history.replaceState({}, document.title, window.location.pathname)
				}}
			>
				<AuthenticatedApp />
			</AuthProvider>
		</BrowserRouter>
	)
}

const MockHostLayout = ({ children }: { children: React.ReactNode }) => {
	return (
		<div className='flex h-screen flex-col overflow-hidden'>
			<MockHostNavigation />
			<div className='w-full flex-1 overflow-auto'>{children}</div>
		</div>
	)
}

export default StandaloneApp
