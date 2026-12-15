// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.ExcelImporter.Api.Services;
using Gaeco.ExcelImporter.Api.Services.Interfaces;
using Microsoft.AspNetCore.Http;
using NSubstitute;
using System.Text;

namespace Gaeco.ExcelImporter.Api.Tests.Services;

public class MappingFileServiceTests
{
    private readonly IMappingFileService _mappingFileService = new MappingFileService();

    [Fact]
    public async Task ParseMappingDocumentAsync_WithNullFile_ThrowsArgumentNullException()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => _mappingFileService.ParseMappingDocumentAsync(null!));
    }

    [Fact]
    public async Task ParseMappingDocumentAsync_WithEmptyFile_ThrowsArgumentException()
    {
        var file = CreateMockFormFile(string.Empty, length: 0);

        await Assert.ThrowsAsync<ArgumentException>(
            () => _mappingFileService.ParseMappingDocumentAsync(file));
    }

    // The whole file is read into a string before it is parsed, so the size is rejected up front
    // rather than after it has been buffered. Without this the only bound was the endpoint's
    // request limit, which is orders of magnitude larger than any mapping document.
    [Fact]
    public async Task ParseMappingDocumentAsync_WithAnOversizedFile_ThrowsBeforeReadingIt()
    {
        var file = CreateMockFormFile("{}", length: (8L * 1024 * 1024) + 1);

        var thrown = await Assert.ThrowsAsync<ArgumentException>(
            () => _mappingFileService.ParseMappingDocumentAsync(file));

        Assert.Contains("8 MB", thrown.Message);
        // Rejected on Length alone: the stream must never have been opened.
        file.DidNotReceive().OpenReadStream();
    }

    [Fact]
    public async Task ParseMappingDocumentAsync_AtTheSizeLimit_ReadsTheFile()
    {
        var file = CreateMockFormFile("not a mapping document", length: 8L * 1024 * 1024);

        // Parsing fails on the content, not on the size - which is what shows the limit let it
        // through rather than rejecting it one byte early.
        await Assert.ThrowsAnyAsync<Exception>(
            () => _mappingFileService.ParseMappingDocumentAsync(file));

        file.Received().OpenReadStream();
    }

    private static IFormFile CreateMockFormFile(string content, long length)
    {
        var file = Substitute.For<IFormFile>();
        file.Length.Returns(length);
        file.FileName.Returns("test.mapping");
        file.OpenReadStream().Returns(_ => new MemoryStream(Encoding.UTF8.GetBytes(content)));
        return file;
    }
}
