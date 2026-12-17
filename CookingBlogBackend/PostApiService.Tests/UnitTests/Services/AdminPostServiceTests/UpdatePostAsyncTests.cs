using Microsoft.AspNetCore.Http;
using PostApiService.Infrastructure.Common;
using PostApiService.Infrastructure.Constants;
using PostApiService.Models.Dto.Response;
using System.Linq.Expressions;

namespace PostApiService.Tests.UnitTests.Services.AdminPostServiceTests
{
    public class UpdatePostAsyncTests : AdminPostServiceTestsBase
    {
        [Fact]
        public async Task UpdatePostAsync_ShouldReturnUnauthorized_WhenUserNotAuthenticated()
        {
            // Arrange
            const int postId = 1;
            var dto = TestDataHelper.GetPostUpdateDto();

            _mockWebContext.UserId.Returns(string.Empty);

            // Act
            var result = await _adminPostService.UpdatePostAsync(postId, dto);

            // Assert
            Assert.NotNull(result);
            Assert.False(result.IsSuccess);
            Assert.Equal(ResultStatus.Unauthorized, result.Status);
            Assert.Equal(Auth.LoginM.Errors.UnauthorizedAccess, result.Message);
            Assert.Equal(Auth.LoginM.Errors.UnauthorizedAccessCode, result.ErrorCode);

            await _mockRepository.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
            await _mockCacheService.DidNotReceive().RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task UpdatePostAsync_ShouldReturnForbidden_WhenUserIsNotAdminOrContributor()
        {
            // Arrange
            const int postId = 1;
            var dto = TestDataHelper.GetPostUpdateDto();

            _mockWebContext.UserId.Returns("regular-user-id");
            _mockWebContext.IsAdmin.Returns(false);
            _mockWebContext.IsContributor.Returns(false);

            // Act
            var result = await _adminPostService.UpdatePostAsync(postId, dto);

            // Assert
            Assert.NotNull(result);
            Assert.False(result.IsSuccess);
            Assert.Equal(ResultStatus.Forbidden, result.Status);
            Assert.Null(result.Value);

            await _mockRepository.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
            await _mockCacheService.DidNotReceive().RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task UpdatePostAsync_ShouldReturnForbidden_WhenContributorUpdatesForeignPost()
        {
            // Arrange
            const int postId = 1;
            var post = ArrangeSuccessfulUpdate(postId, OldPreviewUrl);
            post.AuthorId = "contributor-2-id";

            _mockWebContext.UserId.Returns("contributor-1-id");
            _mockWebContext.IsAdmin.Returns(false);
            _mockWebContext.IsContributor.Returns(true);

            var dto = TestDataHelper.GetPostUpdateDto(
                title: "Title", slug: "slug", content: "Some valid content");

            // Act
            var result = await _adminPostService.UpdatePostAsync(postId, dto);

            // Assert
            Assert.NotNull(result);
            Assert.False(result.IsSuccess);
            Assert.Equal(ResultStatus.Forbidden, result.Status);
            Assert.Null(result.Value);

            await _mockRepository.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
            await _mockCacheService.DidNotReceive().RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task UpdatePostAsync_ShouldSucceed_WhenAdminUpdatesForeignPost()
        {
            // Arrange
            const int postId = 1;
            var post = ArrangeSuccessfulUpdate(postId, OldPreviewUrl);
            post.AuthorId = "another-author-id";

            // Act
            var result = await _adminPostService.UpdatePostAsync(postId, TestDataHelper.GetPostUpdateDto());

            // Assert
            Assert.True(result.IsSuccess);
            await _mockRepository.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task UpdatePostAsync_ShouldReturnInvalid_WhenPostIsEmpty()
        {
            // Arrange
            const int postId = 1;
            ArrangeSuccessfulUpdate(postId, OldPreviewUrl);
            _mockSanitizationService.SanitizePost(Arg.Any<string>()).Returns(string.Empty);

            var dto = TestDataHelper.GetPostUpdateDto(content: "<script></script>");

            // Act
            var result = await _adminPostService.UpdatePostAsync(postId, dto);

            // Assert
            Assert.NotNull(result);
            Assert.False(result.IsSuccess);
            Assert.Equal(ResultStatus.Invalid, result.Status);
            Assert.Null(result.Value);
            Assert.Equal(PostM.Errors.Empty, result.Message);
            Assert.Equal(PostM.Errors.EmptyCode, result.ErrorCode);

            _mockSanitizationService.Received(1).SanitizePost(Arg.Any<string>());
            await _mockRepository.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
            await _mockCacheService.DidNotReceive().RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task UpdatePostAsync_ShouldReturnNotFound_WhenPostDoesNotExist()
        {
            // Arrange
            const int postId = 1;
            ArrangeSuccessfulUpdate(postId, OldPreviewUrl);
            _mockRepository.GetByIdWithAuthorsAsync(postId, Arg.Any<CancellationToken>())
                .Returns((Post?)null);

            var dto = TestDataHelper.GetPostUpdateDto(content: "<script>alert('xss')</script>");

            // Act
            var result = await _adminPostService.UpdatePostAsync(postId, dto);

            // Assert
            Assert.NotNull(result);
            Assert.False(result.IsSuccess);
            Assert.Equal(ResultStatus.NotFound, result.Status);
            Assert.Equal(PostM.Errors.PostNotFound, result.Message);
            Assert.Equal(PostM.Errors.PostNotFoundCode, result.ErrorCode);

            await _mockRepository.Received(1).GetByIdWithAuthorsAsync(postId, Arg.Any<CancellationToken>());
            await _mockRepository.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
            await _mockCacheService.DidNotReceive().RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task UpdatePostAsync_ShouldReturnConflict_WhenTitleAlreadyExistsForAnotherPost()
        {
            // Arrange
            const int postId = 1;
            ArrangeSuccessfulUpdate(postId, OldPreviewUrl);

            _mockRepository.AnyAsync(Arg.Any<Expression<Func<Post, bool>>>(), Arg.Any<CancellationToken>())
                .Returns(true, false);

            var dto = TestDataHelper.GetPostUpdateDto(title: "Existing Title", content: "Test post content");

            // Act
            var result = await _adminPostService.UpdatePostAsync(postId, dto);

            // Assert
            Assert.NotNull(result);
            Assert.False(result.IsSuccess);
            Assert.Equal(ResultStatus.Conflict, result.Status);
            Assert.Equal(string.Format(PostM.Errors.PostTitleAlreadyExist, dto.Title), result.Message);
            Assert.Equal(PostM.Errors.PostTitleAlreadyExistCode, result.ErrorCode);

            await _mockRepository.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
            await _mockCacheService.DidNotReceive().RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task UpdatePostAsync_ShouldReturnConflict_WhenSlugAlreadyExistsForAnotherPost()
        {
            // Arrange
            const int postId = 1;
            ArrangeSuccessfulUpdate(postId, OldPreviewUrl);

            _mockRepository.AnyAsync(Arg.Any<Expression<Func<Post, bool>>>(), Arg.Any<CancellationToken>())
                .Returns(false, true);

            var dto = TestDataHelper.GetPostUpdateDto(slug: "existing-slug", content: "Test post content");

            // Act
            var result = await _adminPostService.UpdatePostAsync(postId, dto);

            // Assert
            Assert.NotNull(result);
            Assert.False(result.IsSuccess);
            Assert.Equal(ResultStatus.Conflict, result.Status);
            Assert.Equal(string.Format(PostM.Errors.PostSlugAlreadyExist, dto.Slug), result.Message);
            Assert.Equal(PostM.Errors.PostSlugAlreadyExistCode, result.ErrorCode);

            await _mockRepository.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
            await _mockCacheService.DidNotReceive().RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task UpdatePostAsync_ShouldReturnNotFound_WhenCategoryDoesNotExists()
        {
            // Arrange
            const int postId = 1;
            ArrangeSuccessfulUpdate(postId, OldPreviewUrl);
            _mockCategoryService.ExistsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(false);

            var dto = TestDataHelper.GetPostUpdateDto(categoryId: 2);

            // Act
            var result = await _adminPostService.UpdatePostAsync(postId, dto);

            // Assert
            Assert.NotNull(result);
            Assert.False(result.IsSuccess);
            Assert.Equal(ResultStatus.NotFound, result.Status);
            Assert.Null(result.Value);
            Assert.Equal(CategoryM.Errors.CategoryNotFound, result.Message);
            Assert.Equal(PostM.Errors.CategoryNotFoundCode, result.ErrorCode);

            await _mockCategoryService.Received(1)
                .ExistsAsync(Arg.Is(dto.CategoryId!.Value), Arg.Any<CancellationToken>());
            await _mockRepository.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
            await _mockCacheService.DidNotReceive().RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task UpdatePostAsync_ShouldNotCheckCategory_WhenCategoryUnchanged()
        {
            // Arrange
            const int postId = 1;
            var post = ArrangeSuccessfulUpdate(postId, OldPreviewUrl);
            post.CategoryId = 1;

            // Act
            var result = await _adminPostService.UpdatePostAsync(postId, TestDataHelper.GetPostUpdateDto());

            // Assert
            Assert.True(result.IsSuccess);
            await _mockCategoryService.DidNotReceive()
                .ExistsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>());
        }
        
        [Fact]
        public async Task UpdatePostAsync_ShouldReturnSuccess_WhenPostUpdatedSuccessfully()
        {
            // Arrange
            const int postId = 1;
            var ct = CancellationToken.None;
            var post = ArrangeSuccessfulUpdate(postId, OldPreviewUrl);
            post.Slug = "classic-pie";
            post.CategoryId = 99;

            var dto = TestDataHelper.GetPostUpdateDto(slug: "classic-pie", categoryId: 99);

            _mockCategoryService.GetSlugByIdAsync(99, ct).Returns("desserts");

            // Act
            var result = await _adminPostService.UpdatePostAsync(postId, dto, ct);

            // Assert
            Assert.NotNull(result);
            Assert.True(result.IsSuccess);
            Assert.Equal(ResultStatus.Success, result.Status);
            Assert.Equal(PostM.Success.PostUpdatedSuccessfully, result.Message);

            var data = Assert.IsType<PostAdminDetailsDto>(result.Value);
            Assert.Equal(dto.Title, data.Title);
            Assert.Equal(dto.Slug, data.Slug);

            await _mockRepository.Received(1).SaveChangesAsync(ct);
            await _mockPostImageRepository.DidNotReceive()
                .GetUnattachedByUrlsAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>());
            await _mockCacheService.Received(1)
                .RemoveAsync(CacheConstants.PostBySlug("desserts", "classic-pie"), ct);
            await _mockCacheService.DidNotReceive()
                .RemoveAsync(Arg.Is<string>(k => k != CacheConstants.PostBySlug("desserts", "classic-pie")), ct);
        }

        [Fact]
        public async Task UpdatePostAsync_ShouldInvalidateBothOldAndNewCacheKeys_WhenSlugChanges()
        {
            // Arrange
            const int postId = 1;
            var ct = CancellationToken.None;
            var post = ArrangeSuccessfulUpdate(postId, OldPreviewUrl);
            post.Slug = "old-post-slug";
            post.CategoryId = 1;

            _mockCategoryService.GetSlugByIdAsync(1, ct).Returns("desserts");

            var dto = TestDataHelper.GetPostUpdateDto(
                title: "New Title",
                slug: "new-post-slug",
                categoryId: 1);

            // Act
            var result = await _adminPostService.UpdatePostAsync(postId, dto, ct);

            // Assert
            Assert.True(result.IsSuccess);
            await _mockRepository.Received(1).SaveChangesAsync(ct);
            await _mockCacheService.Received(1)
                .RemoveAsync(CacheConstants.PostBySlug("desserts", "old-post-slug"), ct);
            await _mockCacheService.Received(1)
                .RemoveAsync(CacheConstants.PostBySlug("desserts", "new-post-slug"), ct);
        }

        [Fact]
        public async Task UpdatePostAsync_ShouldInvalidateBothOldAndNewCacheKeys_WhenCategoryChanges()
        {
            // Arrange
            const int postId = 1;
            var ct = CancellationToken.None;
            var post = ArrangeSuccessfulUpdate(postId, OldPreviewUrl);
            post.Slug = "shared-slug";
            post.CategoryId = 1;

            _mockCategoryService.ExistsAsync(2, ct).Returns(true);
            _mockCategoryService.GetSlugByIdAsync(1, ct).Returns("breakfast");
            _mockCategoryService.GetSlugByIdAsync(2, ct).Returns("desserts");

            var dto = TestDataHelper.GetPostUpdateDto(
                title: "Updated Title",
                slug: "shared-slug",
                categoryId: 2);

            // Act
            var result = await _adminPostService.UpdatePostAsync(postId, dto, ct);

            // Assert
            Assert.True(result.IsSuccess);
            await _mockRepository.Received(1).SaveChangesAsync(ct);
            await _mockCacheService.Received(1)
                .RemoveAsync(CacheConstants.PostBySlug("breakfast", "shared-slug"), ct);
            await _mockCacheService.Received(1)
                .RemoveAsync(CacheConstants.PostBySlug("desserts", "shared-slug"), ct);
        }

        [Fact]
        public async Task UpdatePostAsync_ShouldStripHtmlFromTitleAndSlug()
        {
            // Arrange
            const int postId = 1;
            var ct = CancellationToken.None;
            ArrangeSuccessfulUpdate(postId, OldPreviewUrl);

            var dto = TestDataHelper.GetPostUpdateDto(
                title: "<h1>Clean Title</h1>",
                slug: "<b>clean-slug</b>");

            // Act
            var result = await _adminPostService.UpdatePostAsync(postId, dto, ct);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal("Clean Title", result.Value!.Title);
            Assert.Equal("clean-slug", result.Value.Slug);

            await _mockRepository.Received(1).SaveChangesAsync(ct);
        }

        [Fact]
        public async Task UpdatePostAsync_ShouldReplacePreviewAndDeleteOld_WhenNewFileProvided()
        {
            // Arrange
            const int postId = 1;
            var post = ArrangeSuccessfulUpdate(postId, OldPreviewUrl);
            var file = Substitute.For<IFormFile>();
            var dto = TestDataHelper.GetPostUpdateDto(slug: "<b>clean-slug</b>", previewImage: file);

            _mockFileStorageService.SavePostPreviewAsync(file, "clean-slug")
                .Returns(Result<string>.Success(NewPreviewUrl));
            _mockFileStorageService.DeleteByUrlAsync(OldPreviewUrl).Returns(Result.Success());

            // Act
            var result = await _adminPostService.UpdatePostAsync(postId, dto);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(NewPreviewUrl, post.PreviewImageUrl);
            Assert.Equal(NewPreviewUrl, result.Value!.PreviewImageUrl);

            await _mockFileStorageService.Received(1).SavePostPreviewAsync(file, "clean-slug");
            await _mockFileStorageService.Received(1).DeleteByUrlAsync(OldPreviewUrl);
            await _mockRepository.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task UpdatePostAsync_ShouldKeepPreview_WhenNoFileProvided()
        {
            // Arrange
            const int postId = 1;
            var post = ArrangeSuccessfulUpdate(postId, OldPreviewUrl);
            var dto = TestDataHelper.GetPostUpdateDto();

            // Act
            var result = await _adminPostService.UpdatePostAsync(postId, dto);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(OldPreviewUrl, post.PreviewImageUrl);

            await _mockFileStorageService.DidNotReceive()
                .SavePostPreviewAsync(Arg.Any<IFormFile>(), Arg.Any<string>());
            await _mockFileStorageService.DidNotReceive().DeleteByUrlAsync(Arg.Any<string>());
        }

        [Fact]
        public async Task UpdatePostAsync_ShouldReturnInvalid_WhenImageUploadFails()
        {
            // Arrange
            const int postId = 1;
            var post = ArrangeSuccessfulUpdate(postId, OldPreviewUrl);
            var dto = TestDataHelper.GetPostUpdateDto(previewImage: Substitute.For<IFormFile>());

            _mockFileStorageService.SavePostPreviewAsync(Arg.Any<IFormFile>(), Arg.Any<string>())
                .Returns(Result<string>.Error(ImageM.Errors.UploadFailed, ImageM.Errors.UploadFailedCode));

            // Act
            var result = await _adminPostService.UpdatePostAsync(postId, dto);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(ResultStatus.Invalid, result.Status);
            Assert.Equal(ImageM.Errors.UploadFailed, result.Message);
            Assert.Equal(OldPreviewUrl, post.PreviewImageUrl);

            await _mockRepository.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
            await _mockFileStorageService.DidNotReceive().DeleteByUrlAsync(Arg.Any<string>());
            await _mockCacheService.DidNotReceive().RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task UpdatePostAsync_ShouldStillSucceed_WhenDeletingOldPreviewFails()
        {
            // Arrange
            const int postId = 1;
            var post = ArrangeSuccessfulUpdate(postId, OldPreviewUrl);
            var dto = TestDataHelper.GetPostUpdateDto(previewImage: Substitute.For<IFormFile>());

            _mockFileStorageService.SavePostPreviewAsync(Arg.Any<IFormFile>(), Arg.Any<string>())
                .Returns(Result<string>.Success(NewPreviewUrl));
            _mockFileStorageService.DeleteByUrlAsync(OldPreviewUrl)
                .Returns(Result.Error(ImageM.Errors.DeleteFailed, ImageM.Errors.DeleteFailedCode));

            // Act
            var result = await _adminPostService.UpdatePostAsync(postId, dto);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(NewPreviewUrl, post.PreviewImageUrl);
            await _mockRepository.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task UpdatePostAsync_ShouldNotUploadImage_WhenSlugConflicts()
        {
            // Arrange
            const int postId = 1;
            ArrangeSuccessfulUpdate(postId, OldPreviewUrl);
            _mockRepository.AnyAsync(Arg.Any<Expression<Func<Post, bool>>>(), Arg.Any<CancellationToken>())
                .Returns(true);

            var dto = TestDataHelper.GetPostUpdateDto(previewImage: Substitute.For<IFormFile>());

            // Act
            var result = await _adminPostService.UpdatePostAsync(postId, dto);

            // Assert
            Assert.Equal(ResultStatus.Conflict, result.Status);
            await _mockFileStorageService.DidNotReceive()
                .SavePostPreviewAsync(Arg.Any<IFormFile>(), Arg.Any<string>());
            await _mockCacheService.DidNotReceive().RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task UpdatePostAsync_ShouldDetachRemovedContentImages_WhenImageRemovedFromContent()
        {
            // Arrange
            const int postId = 1;
            const string keptUrl = "https://res.cloudinary.com/demo/image/upload/post-content/kept.webp";
            const string removedUrl = "https://res.cloudinary.com/demo/image/upload/post-content/removed.webp";
            var sanitizedHtml = $"<p>Updated text</p><img src=\"{keptUrl}\" />";

            ArrangeSuccessfulUpdate(postId, OldPreviewUrl);
            _mockSanitizationService.SanitizePost(Arg.Any<string>()).Returns(sanitizedHtml);

            var keptImage = new PostImage { Id = 1, Url = keptUrl, PostId = postId };
            var removedImage = new PostImage { Id = 2, Url = removedUrl, PostId = postId };

            _mockPostImageRepository.GetByPostIdAsync(postId, Arg.Any<CancellationToken>())
                .Returns(new List<PostImage> { keptImage, removedImage });
            _mockPostImageRepository.GetUnattachedByUrlsAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
                .Returns(new List<PostImage>());

            var dto = TestDataHelper.GetPostUpdateDto(content: sanitizedHtml);

            // Act
            var result = await _adminPostService.UpdatePostAsync(postId, dto);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(postId, keptImage.PostId);
            Assert.Null(removedImage.PostId);
            await _mockPostImageRepository.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task UpdatePostAsync_ShouldAttachNewUnattachedContentImages_WhenAddedToContent()
        {
            // Arrange
            const int postId = 1;
            const string newUrl = "https://res.cloudinary.com/demo/image/upload/post-content/new-img.webp";
            var sanitizedHtml = $"<p>Updated text</p><img src=\"{newUrl}\" />";

            ArrangeSuccessfulUpdate(postId, OldPreviewUrl);
            _mockSanitizationService.SanitizePost(Arg.Any<string>()).Returns(sanitizedHtml);

            var newImage = new PostImage { Id = 5, Url = newUrl, PostId = null };

            _mockPostImageRepository.GetByPostIdAsync(postId, Arg.Any<CancellationToken>())
                .Returns(new List<PostImage>());
            _mockPostImageRepository.GetUnattachedByUrlsAsync(
                    Arg.Is<IEnumerable<string>>(urls => urls.Contains(newUrl)),
                    Arg.Any<CancellationToken>())
                .Returns(new List<PostImage> { newImage });

            var dto = TestDataHelper.GetPostUpdateDto(content: sanitizedHtml);

            // Act
            var result = await _adminPostService.UpdatePostAsync(postId, dto);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(postId, newImage.PostId);
            await _mockPostImageRepository.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        }
    }
}