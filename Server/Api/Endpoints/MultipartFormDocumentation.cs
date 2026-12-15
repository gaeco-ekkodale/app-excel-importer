// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Endpoints;

using NJsonSchema;
using NSwag;
using NSwag.Generation.AspNetCore;
using NSwag.Generation.Processors;
using NSwag.Generation.Processors.Contexts;

/// <summary>
/// One field of a documented multipart form.
/// </summary>
/// <param name="Name">The form field name.</param>
/// <param name="IsFile">Whether the field carries a file rather than a value.</param>
/// <param name="Description">What the field holds.</param>
public sealed record MultipartFormField(string Name, bool IsFile, string Description);

/// <summary>
/// Endpoint metadata describing the multipart form an endpoint reads by hand, for the OpenAPI
/// document only.
/// </summary>
/// <remarks>
/// The upload endpoints deliberately carry no accepts metadata: endpoint routing would answer a
/// request without a form content type with 415, where the MVC controller answered 400 with the
/// missing fields. This describes the form to Swagger without constraining the route.
/// </remarks>
/// <param name="Fields">The form fields, all required.</param>
public sealed record MultipartFormDocumentation(IReadOnlyList<MultipartFormField> Fields);

/// <summary>
/// Adds a <c>multipart/form-data</c> request body to every operation whose endpoint carries
/// <see cref="MultipartFormDocumentation"/>.
/// </summary>
public sealed class MultipartFormOperationProcessor : IOperationProcessor
{
    /// <inheritdoc />
    public bool Process(OperationProcessorContext context)
    {
        if (context is not AspNetCoreOperationProcessorContext aspNetCoreContext)
            return true;

        var form = aspNetCoreContext.ApiDescription.ActionDescriptor.EndpointMetadata
            .OfType<MultipartFormDocumentation>()
            .FirstOrDefault();

        if (form is null)
            return true;

        var schema = new JsonSchema { Type = JsonObjectType.Object };

        foreach (var field in form.Fields)
        {
            schema.Properties[field.Name] = new JsonSchemaProperty
            {
                Type = JsonObjectType.String,
                Format = field.IsFile ? JsonFormatStrings.Binary : null,
                Description = field.Description,
            };
            schema.RequiredProperties.Add(field.Name);
        }

        var requestBody = new OpenApiRequestBody { IsRequired = true };
        requestBody.Content["multipart/form-data"] = new OpenApiMediaType { Schema = schema };
        context.OperationDescription.Operation.RequestBody = requestBody;

        return true;
    }
}
