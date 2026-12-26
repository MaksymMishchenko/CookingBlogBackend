using MockQueryable;
using PostApiService.Infrastructure.Common;
using PostApiService.Infrastructure.Constants;
using PostApiService.Infrastructure.Services;
using PostApiService.Interfaces;
using PostApiService.Models.Dto.Response;
using PostApiService.Repositories;
using PostApiService.Services;
using static PostApiService.Infrastructure.Constants.LogMessages;

namespace PostApiService.Tests.UnitTests.Services
{
    public class CommentServiceTests
    {
        private readonly ICommentRepository _mockCommentRepo;
        private readonly IHtmlSanitizationService _mockSanitizeService;
        private readonly IPostRepository _mockPostRepo;
        private readonly ICacheService _mockCacheService;
        private readonly IWebContext _mockWebContext;
        private readonly CommentService _service;

        public CommentServiceTests()
        {
            _mockCommentRepo = Substitute.For<ICommentRepository>();
            _mockSanitizeService = Substitute.For<IHtmlSanitizationService>();
            _mockPostRepo = Substitute.For<IPostRepository>();
            _mockCacheService = Substitute.For<ICacheService>();
            _mockWebContext = Substitute.For<IWebContext>();

            _service = new CommentService(_mockCommentRepo, _mockSanitizeService, _mockPostRepo, _mockCacheService, _mockWebContext);
        }        

        [Fact]
        public async Task GetCommentsByPostIdAsync_PostNotFound_ReturnsNotFoundResult()
        {
            // Arrange
            var postId = 99;
            _mockPostRepo.IsPostActiveAsync(postId, Arg.Any<CancellationToken>())
                .Returns(false);

            // Act
            var result = await _service.GetCommentsByPostIdAsync(postId);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(ResultStatus.NotFound, result.Status);
            Assert.Equal(PostM.Errors.PostNotFoundCode, result.ErrorCode);

            _mockCommentRepo.DidNotReceive().GetQueryByPostId(Arg.Any<int>());

            await _mockCacheService.DidNotReceive().GetAsync<long?>(Arg.Any<string>(), Arg.Any<CancellationToken>());
            await _mockCacheService.DidNotReceive().GetAsync<CommentScrollResponse<CommentDto>>(Arg.Any<string>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task GetCommentsByPostIdAsync_FirstPage_ReturnsCommentsWithCursor()
        {
            // Arrange
            int postId = 1;
            var pageSize = 2;
            var versionKey = CacheConstants.CommentsVersion(postId);
            var expectedCacheKey = CacheConstants.CommentsByPost(postId, version: 1, lastId: null, pageSize: pageSize);

            _mockPostRepo.IsPostActiveAsync(postId, Arg.Any<CancellationToken>())
                .Returns(true);

            _mockCacheService.GetAsync<long?>(versionKey, Arg.Any<CancellationToken>())
                .Returns((long?)null);
            _mockCacheService.GetAsync<CommentScrollResponse<CommentDto>>(expectedCacheKey, Arg.Any<CancellationToken>())
                .Returns((CommentScrollResponse<CommentDto>?)null);

            var commentsList = new List<Comment>
            {
                new Comment { Id = 10, PostId = postId, Content = "Newest", UserId = "u1", User = new IdentityUser { UserName = "Max" }, ParentId = null },
                new Comment { Id = 9, PostId = postId, Content = "Older", UserId = "u2", User = new IdentityUser { UserName = "Vika" }, ParentId = null },
                new Comment { Id = 1, PostId = postId, Content = "Oldest", UserId = "u3", User = new IdentityUser { UserName = "Oleg" }, ParentId = null }
            };

            var mockQuery = commentsList.AsQueryable().BuildMock();

            _mockCommentRepo.GetQueryByPostId(postId)
                .Returns(mockQuery);

            // Act
            var result = await _service.GetCommentsByPostIdAsync(postId, lastId: null, pageSize: pageSize);

            // Assert
            Assert.True(result.IsSuccess);
            var response = result.Value;

            Assert.Equal(3, response!.TotalCount);
            Assert.Equal(2, response.Items.Count());
            Assert.Equal(10, response.Items.First().Id);
            Assert.Equal(9, response.LastId);
            Assert.True(response.HasNextPage);

            await _mockCacheService.Received(1).SetAsync(
                expectedCacheKey,
                response,
                CacheConstants.Ttl.CommentsByPost,
                Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task GetCommentsByPostIdAsync_WithLastId_ReturnsOlderComments()
        {
            // Arrange
            var postId = 1;
            var lastId = 10;
            var pageSize = 5;
            var versionKey = CacheConstants.CommentsVersion(postId);
            var expectedCacheKey = CacheConstants.CommentsByPost(postId, version: 1, lastId: lastId, pageSize: pageSize);

            _mockPostRepo.IsPostActiveAsync(postId, Arg.Any<CancellationToken>())
                .Returns(true);
            _mockCacheService.GetAsync<long?>(versionKey, Arg.Any<CancellationToken>())
                .Returns((long?)null);
            _mockCacheService.GetAsync<CommentScrollResponse<CommentDto>>(expectedCacheKey, Arg.Any<CancellationToken>())
                .Returns((CommentScrollResponse<CommentDto>?)null);

            var commentsList = new List<Comment>
            {
                new Comment { Id = 10, PostId = postId, Content = "Ten", UserId = "u10", ParentId = null, User = new IdentityUser { UserName = "User10" } },
                new Comment { Id = 5, PostId = postId, Content = "Five", UserId = "u5", ParentId = null, User = new IdentityUser { UserName = "User5" } },
                new Comment { Id = 2, PostId = postId, Content = "Two", UserId = "u2", ParentId = null, User = new IdentityUser { UserName = "User2" } }
            };

            var mockQuery = commentsList.AsQueryable().BuildMock();

            _mockCommentRepo.GetQueryByPostId(postId)
                .Returns(mockQuery);

            // Act
            var result = await _service.GetCommentsByPostIdAsync(postId, lastId: lastId, pageSize: pageSize);

            // Assert
            Assert.True(result.IsSuccess);
            var response = result.Value!;
            Assert.Equal(2, response.TotalCount);
            Assert.Equal(2, response.Items.Count());
            Assert.All(response.Items, c => Assert.True(c.Id < lastId));
            Assert.Equal(5, response.Items.First().Id);
            Assert.Equal(2, response.LastId);
            Assert.False(response.HasNextPage);

            await _mockCacheService.Received(1).SetAsync(
                expectedCacheKey,
                response,
                CacheConstants.Ttl.CommentsByPost,
                Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task GetCommentsByPostIdAsync_ShouldReturnCachedResult_WhenCacheHit()
        {
            // Arrange
            const int postId = 1;
            const int pageSize = 5;
            const long version = 3;
            var versionKey = CacheConstants.CommentsVersion(postId);
            var expectedCacheKey = CacheConstants.CommentsByPost(postId, version, lastId: null, pageSize: pageSize);
            var cachedResponse = new CommentScrollResponse<CommentDto>(
                Items: Array.Empty<CommentDto>(),
                LastId: null,
                HasNextPage: false,
                TotalCount: 0);

            _mockPostRepo.IsPostActiveAsync(postId, Arg.Any<CancellationToken>()).Returns(true);
            _mockCacheService.GetAsync<long?>(versionKey, Arg.Any<CancellationToken>()).Returns(version);
            _mockCacheService.GetAsync<CommentScrollResponse<CommentDto>>(expectedCacheKey, Arg.Any<CancellationToken>())
                .Returns(cachedResponse);

            // Act
            var result = await _service.GetCommentsByPostIdAsync(postId, lastId: null, pageSize: pageSize);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Same(cachedResponse, result.Value);

            _mockCommentRepo.DidNotReceive().GetQueryByPostId(Arg.Any<int>());
            await _mockCacheService.DidNotReceive().SetAsync(
                Arg.Any<string>(),
                Arg.Any<CommentScrollResponse<CommentDto>>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task AddCommentAsync_ShouldFail_WhenPostDoesNotExist()
        {
            // Arrange
            const int postId = 1;
            const string content = "content";

            _mockWebContext.UserId.Returns("user-1");

            _mockSanitizeService.SanitizeComment(content).Returns(content);

            _mockPostRepo.IsPostActiveAsync(postId, Arg.Any<CancellationToken>()).Returns(false);

            // Act
            var result = await _service.AddCommentAsync(postId, content, null);

            // Assert
            Assert.Equal(ResultStatus.NotFound, result.Status);
            await _mockCommentRepo.DidNotReceive().AddAsync(Arg.Any<Comment>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task AddCommentAsync_ShouldSaveComment_WithCorrectParentId()
        {
            // Arrange
            const int postId = 1;
            const int parentId = 99;
            var versionKey = CacheConstants.CommentsVersion(postId);
            _mockWebContext.UserId.Returns("user-1");
            _mockSanitizeService.SanitizeComment(Arg.Any<string>()).Returns("Safe content");
            _mockPostRepo.IsPostActiveAsync(postId, Arg.Any<CancellationToken>()).Returns(true);
            _mockCacheService.GetAsync<long?>(versionKey, Arg.Any<CancellationToken>()).Returns((long?)1);

            // Act
            var result = await _service.AddCommentAsync(postId, "content", parentId);

            // Assert
            Assert.True(result.IsSuccess);
            await _mockCommentRepo.Received(1).AddAsync(Arg.Is<Comment>(c =>
                c.ParentId == parentId && c.PostId == postId), Arg.Any<CancellationToken>());
            await _mockCacheService.Received(1).SetAsync(
                versionKey,
                2L,
                CacheConstants.Ttl.CommentsVersion,
                Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task AddCommentAsync_ShouldFail_WhenContentIsXssOnly()
        {
            _mockWebContext.UserId.Returns("user-1");
            _mockSanitizeService.SanitizeComment(Arg.Any<string>()).Returns(string.Empty);

            var result = await _service.AddCommentAsync(1, "<script></script>", null);

            Assert.Equal(ResultStatus.Invalid, result.Status);

            await _mockCacheService.DidNotReceive().SetAsync(
                Arg.Any<string>(),
                Arg.Any<long>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task UpdateCommentAsync_ShouldReturnUnauthorized_WhenUserNotAuthenticated()
        {
            // Arrange
            const int postId = 1;
            _mockWebContext.UserId.Returns(string.Empty);

            // Act 
            var result = await _service.UpdateCommentAsync(postId, "Valid comment content");

            // Assert
            Assert.NotNull(result);
            Assert.False(result.IsSuccess);
            Assert.Equal(ResultStatus.Unauthorized, result.Status);
            Assert.Equal(Auth.LoginM.Errors.UnauthorizedAccess, result.Message);
            Assert.Equal(Auth.LoginM.Errors.UnauthorizedAccessCode, result.ErrorCode);

            await _mockCommentRepo.DidNotReceive().AddAsync(Arg.Any<Comment>(), Arg.Any<CancellationToken>());
            await _mockCacheService.DidNotReceive().SetAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task UpdateCommentAsync_ShouldReturnInvalid_WhenCommentIsEmpty()
        {
            // Arrange
            const int postId = 1;
            const string invalidComment = "<script></script>";

            _mockWebContext.UserId.Returns("3f2504e0-4f89-11d3-9a0c-0305e82c3301");
            _mockSanitizeService.SanitizeComment(invalidComment).Returns(string.Empty);

            // Act 
            var result = await _service.UpdateCommentAsync(postId, invalidComment);

            // Assert
            Assert.NotNull(result);
            Assert.False(result.IsSuccess);
            Assert.Equal(ResultStatus.Invalid, result.Status);
            Assert.Equal(CommentM.Errors.Empty, result.Message);
            Assert.Equal(CommentM.Errors.EmptyCode, result.ErrorCode);

            await _mockCommentRepo.DidNotReceive().AddAsync(Arg.Any<Comment>(), Arg.Any<CancellationToken>());
            await _mockCacheService.DidNotReceive().SetAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task UpdateCommentAsync_ShouldReturnNotFoundResult_WhenCommentDoesNotExist()
        {
            // Arrange
            const int commentId = 99999;
            const string validComment = "Test comment content";

            _mockWebContext.UserId.Returns("3f2504e0-4f89-11d3-9a0c-0305e82c3301");
            _mockSanitizeService.SanitizeComment(Arg.Any<string>()).Returns(validComment);
            _mockCommentRepo.GetWithUserAsync(commentId, Arg.Any<CancellationToken>())
                .Returns((Comment)null!);

            // Act
            var result = await _service.UpdateCommentAsync(commentId, validComment);

            // Assert
            Assert.NotNull(result);
            Assert.False(result.IsSuccess);
            Assert.Equal(ResultStatus.NotFound, result.Status);
            Assert.Null(result.Value);
            Assert.Equal(CommentM.Errors.NotFound, result.Message);
            Assert.Equal(CommentM.Errors.NotFoundCode, result.ErrorCode);

            _mockSanitizeService.Received(1).SanitizeComment(Arg.Any<string>());

            await _mockCommentRepo.Received(1).GetWithUserAsync(commentId, Arg.Any<CancellationToken>());
            await _mockCommentRepo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
            await _mockCacheService.DidNotReceive().SetAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task UpdateCommentAsync_ShouldReturnForbidden_WhenUserIsNotOwnerAndNotAdmin()
        {
            // Arrange
            var currentUserId = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
            var ownerId = "3f2504e0-4f89-11d3-9a0c-0305e82c3302";
            var commentId = 10;
            const string hackComment = "<script>Hack content</script>";

            var existingComment = new Comment { Id = commentId, UserId = ownerId, User = new IdentityUser { Id = ownerId } };

            _mockWebContext.UserId.Returns(currentUserId);
            _mockCommentRepo.GetWithUserAsync(commentId, Arg.Any<CancellationToken>()).Returns(existingComment);
            _mockSanitizeService.SanitizeComment(Arg.Any<string>()).Returns(hackComment);
            _mockWebContext.IsAdmin.Returns(false);
            _mockWebContext.IpAddress.Returns("127.0.0.1");

            // Act
            var result = await _service.UpdateCommentAsync(commentId, hackComment);

            // Assert
            Assert.Equal(ResultStatus.Forbidden, result.Status);
            Assert.Equal(CommentM.Errors.AccessDenied, result.Message);
            Assert.Equal(CommentM.Errors.AccessDeniedCode, result.ErrorCode);

            await _mockCommentRepo.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
            await _mockCacheService.DidNotReceive().SetAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task UpdateCommentAsync_ShouldSucceedAndMarkAsAdminEdited_WhenUserIsAdmin()
        {
            // Arrange
            const string adminId = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
            const string ownerId = "3f2504e0-4f89-11d3-9a0c-0305e82c3302";
            const int postId = 7;
            var commentId = 10;
            var newContent = "Moderated content";
            var versionKey = CacheConstants.CommentsVersion(postId);

            var existingComment = new Comment
            {
                Id = commentId,
                PostId = postId,
                UserId = ownerId,
                User = new IdentityUser { Id = ownerId, UserName = "Author" }
            };
            var adminUser = new IdentityUser { Id = adminId, UserName = "Admin" };

            _mockWebContext.UserId.Returns(adminId);
            _mockCommentRepo.GetWithUserAsync(commentId, Arg.Any<CancellationToken>()).Returns(existingComment);
            _mockSanitizeService.SanitizeComment(Arg.Any<string>()).Returns(newContent);
            _mockWebContext.IsAdmin.Returns(true);
            _mockWebContext.IpAddress.Returns("127.0.0.1");
            _mockCacheService.GetAsync<long?>(versionKey, Arg.Any<CancellationToken>()).Returns((long?)2);

            // Act
            var result = await _service.UpdateCommentAsync(commentId, newContent);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(newContent, existingComment.Content);

            await _mockCommentRepo.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
            await _mockCacheService.Received(1).SetAsync(
                versionKey,
                3L,
                CacheConstants.Ttl.CommentsVersion,
                Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task UpdateCommentAsync_ShouldSucceed_WhenUserIsOwner()
        {
            // Arrange
            const string userId = "3f2504e0-4f89-11d3-9a0c-0305e82c3302";
            const int postId = 4;
            const int commentId = 10;
            var newContent = "My updated comment";
            var versionKey = CacheConstants.CommentsVersion(postId);

            var currentUser = new IdentityUser { Id = userId, UserName = "Owner" };
            var existingComment = new Comment
            {
                Id = commentId,
                PostId = postId,
                UserId = userId,
                User = currentUser
            };

            _mockWebContext.UserId.Returns(userId);
            _mockCommentRepo.GetWithUserAsync(commentId, Arg.Any<CancellationToken>()).Returns(existingComment);
            _mockSanitizeService.SanitizeComment(Arg.Any<string>()).Returns(newContent);
            _mockWebContext.IsAdmin.Returns(false);
            _mockWebContext.IpAddress.Returns("127.0.0.1");
            _mockCacheService.GetAsync<long?>(versionKey, Arg.Any<CancellationToken>()).Returns((long?)1);

            // Act
            var result = await _service.UpdateCommentAsync(commentId, newContent);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(newContent, existingComment.Content);

            await _mockCommentRepo.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
            await _mockCacheService.Received(1).SetAsync(
                versionKey,
                2L,
                CacheConstants.Ttl.CommentsVersion,
                Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task DeleteCommentAsync_ShouldReturnUnauthorized_WhenUserNotAuthenticated()
        {
            // Arrange            
            const int commentId = 1;
            _mockWebContext.UserId.Returns(string.Empty);

            // Act 
            var result = await _service.DeleteCommentAsync(commentId);

            // Assert
            Assert.NotNull(result);
            Assert.False(result.IsSuccess);
            Assert.Equal(ResultStatus.Unauthorized, result.Status);
            Assert.Equal(Auth.LoginM.Errors.UnauthorizedAccess, result.Message);
            Assert.Equal(Auth.LoginM.Errors.UnauthorizedAccessCode, result.ErrorCode);

            await _mockCacheService.DidNotReceive().SetAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task DeleteCommentAsync_ShouldReturnNotFoundResult_WhenCommentDoesNotExist()
        {
            // Arrange
            const string userId = "3f2504e0-4f89-11d3-9a0c-0305e82c3302";
            const int invalidCommentId = 99999;

            _mockWebContext.UserId.Returns(userId);

            _mockCommentRepo.GetWithUserAsync(invalidCommentId, Arg.Any<CancellationToken>())
                .Returns((Comment)null!);

            // Act
            var result = await _service.DeleteCommentAsync(invalidCommentId);

            // Assert
            Assert.NotNull(result);
            Assert.False(result.IsSuccess);
            Assert.Equal(ResultStatus.NotFound, result.Status);
            Assert.Equal(CommentM.Errors.NotFound, result.Message);
            Assert.Equal(CommentM.Errors.NotFoundCode, result.ErrorCode);

            await _mockCacheService.DidNotReceive().SetAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task DeleteCommentAsync_ShouldReturnForbidden_WhenUserIsNotOwner()
        {
            // Arrange
            const string currentUserId = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
            const string ownerId = "3f2504e0-4f89-11d3-9a0c-0305e82c3302";
            var commentId = 10;

            var existingComment = new Comment { Id = commentId, UserId = ownerId };
            var currentUser = new IdentityUser { Id = currentUserId };

            _mockCommentRepo.GetWithUserAsync(commentId, Arg.Any<CancellationToken>())
                .Returns(existingComment);

            _mockCommentRepo.HasRepliesAsync(commentId, Arg.Any<CancellationToken>())
                .Returns(false);
            _mockWebContext.UserId.Returns(currentUserId);
            _mockWebContext.IsAdmin.Returns(false);
            _mockWebContext.IpAddress.Returns("127.0.0.1");

            // Act
            var result = await _service.DeleteCommentAsync(commentId);

            // Assert
            Assert.Equal(ResultStatus.Forbidden, result.Status);
            Assert.Equal(CommentM.Errors.AccessDenied, result.Message);
            Assert.Equal(CommentM.Errors.AccessDeniedCode, result.ErrorCode);

            await _mockCacheService.DidNotReceive().SetAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
        }

        [Theory]
        [InlineData("user-owner", "user-owner", false)]
        [InlineData("user-admin", "user-owner", true)]
        public async Task DeleteCommentAsync_ShouldReturnSuccess_AndSaveChanges_WhenUserIsOwnerOrAdmin(
            string currentUserId,
            string commentOwnerId,
            bool isAdmin)
        {
            // Arrange
            const int postId = 8;
            var commentId = 1;
            var ct = CancellationToken.None;
            var versionKey = CacheConstants.CommentsVersion(postId);

            var existingComment = new Comment { Id = commentId, PostId = postId, UserId = commentOwnerId };

            _mockCommentRepo.GetWithUserAsync(commentId, ct).Returns(existingComment);
            _mockCommentRepo.HasRepliesAsync(commentId, ct).Returns(false);
            _mockCacheService.GetAsync<long?>(versionKey, ct).Returns((long?)1);

            _mockWebContext.UserId.Returns(currentUserId);
            _mockWebContext.IsAdmin.Returns(isAdmin);
            _mockWebContext.IpAddress.Returns("127.0.0.1");

            // Act
            var result = await _service.DeleteCommentAsync(commentId, ct);

            // Assert            
            Assert.True(result.IsSuccess);
            Assert.Equal(CommentM.Success.CommentDeletedSuccessfully, result.Message);

            await _mockCommentRepo.Received(1).DeleteAsync(existingComment, ct);
            await _mockCommentRepo.Received(1).SaveChangesAsync(ct);
            await _mockCacheService.Received(1).SetAsync(
                versionKey,
                2L,
                CacheConstants.Ttl.CommentsVersion,
                ct);
        }

        [Fact]
        public async Task DeleteCommentAsync_ShouldPerformSoftDelete_WhenCommentHasReplies()
        {
            // Arrange
            const string userId = "3f2504e0-4f89-11d3-9a0c-0305e82c3302";
            const int postId = 6;
            var commentId = 1;
            var ct = CancellationToken.None;
            var versionKey = CacheConstants.CommentsVersion(postId);

            var existingComment = new Comment
            {
                Id = commentId,
                PostId = postId,
                UserId = userId,
                Content = "Original comment text"
            };

            _mockCommentRepo.GetWithUserAsync(commentId, ct).Returns(existingComment);
            _mockCommentRepo.HasRepliesAsync(commentId, ct).Returns(true);
            _mockCacheService.GetAsync<long?>(versionKey, ct).Returns((long?)4);

            _mockWebContext.UserId.Returns(userId);
            _mockWebContext.IsAdmin.Returns(false);

            // Act
            var result = await _service.DeleteCommentAsync(commentId, ct);

            // Assert            
            Assert.True(result.IsSuccess);
            Assert.Equal(CommentM.Success.CommentDeletedSuccessfully, result.Message);

            Assert.True(existingComment.IsDeleted);
            Assert.Equal(CommentM.Messages.DeletedCommentContent, existingComment.Content);

            await _mockCacheService.Received(1).SetAsync(
                versionKey,
                5L,
                CacheConstants.Ttl.CommentsVersion,
                ct);
        }

        [Fact]
        public async Task DeleteCommentAsync_ShouldReturnSuccessWithoutChanges_WhenCommentIsAlreadyDeleted()
        {
            // Arrange
            const string userId = "3f2504e0-4f89-11d3-9a0c-0305e82c3302";
            var commentId = 1;
            var ct = CancellationToken.None;

            var existingComment = new Comment
            {
                Id = commentId,
                PostId = 3,
                UserId = userId,
                IsDeleted = true,
                Content = CommentM.Messages.DeletedCommentContent
            };

            _mockCommentRepo.GetWithUserAsync(commentId, ct).Returns(existingComment);
            _mockCommentRepo.HasRepliesAsync(commentId, ct).Returns(false);

            _mockWebContext.UserId.Returns(userId);
            _mockWebContext.IsAdmin.Returns(false);

            // Act
            var result = await _service.DeleteCommentAsync(commentId, ct);

            // Assert            
            Assert.True(result.IsSuccess);
            Assert.Equal(CommentM.Success.CommentDeletedSuccessfully, result.Message);

            await _mockCacheService.DidNotReceive().SetAsync(
                Arg.Any<string>(),
                Arg.Any<long>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>());
        }
    }
}
