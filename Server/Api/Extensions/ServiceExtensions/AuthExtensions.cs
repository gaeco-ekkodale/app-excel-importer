// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Extensions.ServiceExtensions;

using Gaeco.ExcelImporter.Api.Options;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

/// <summary>
/// Registers the bearer authentication the API is guarded by. Mirrors the UseCaseService so a token
/// accepted by one gaeco service is accepted by all of them.
/// </summary>
public static class AuthExtensions
{
    /// <summary>
    /// Adds JWT bearer authentication against the configured Keycloak realm - issuer, signature,
    /// lifetime, and the service's own client (<see cref="KeycloakOptions.Audience"/>) in <c>aud</c> -
    /// and a fallback authorization policy requiring an authenticated user.
    /// </summary>
    /// <remarks>
    /// The fallback policy is what actually guards the endpoints: it applies to every action that
    /// carries no authorization attribute of its own, so a new endpoint is protected by default
    /// rather than by remembering to annotate it. It is registered in every environment, including
    /// the local one, which runs as Development.
    /// </remarks>
    /// <param name="services">The service collection. <see cref="KeycloakOptions"/> must already be registered on it.</param>
    /// <param name="environment">Used to relax HTTPS metadata in development, where the realm is served over plain HTTP.</param>
    public static IServiceCollection AddKeycloakAuthentication(
        this IServiceCollection services,
        IHostEnvironment environment)
    {
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer();

        // Configured through the options pattern rather than in the AddJwtBearer callback, so the
        // KeycloakOptions instance comes from the container that ValidateOnStart already checked
        // instead of from a second one built during registration.
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<KeycloakOptions>>((jwt, keycloak) =>
            {
                var realmUrl = keycloak.Value.RealmUrl;

                jwt.Authority = realmUrl;
                jwt.RequireHttpsMetadata = !environment.IsDevelopment();
                jwt.IncludeErrorDetails = true;
                jwt.TokenValidationParameters = new TokenValidationParameters
                {
                    // In the shell the PluginHost exchanges the user's token for one of app-excel-importer;
                    // a token issued for another client of the realm is refused.
                    ValidateAudience = true,
                    ValidAudience = keycloak.Value.Audience,
                    ValidateIssuer = true,
                    ValidIssuer = realmUrl,
                    ValidateIssuerSigningKey = true,
                    ValidateLifetime = true,
                };
            });

        services.AddAuthorization(options =>
        {
            options.FallbackPolicy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .Build();
        });

        return services;
    }
}
