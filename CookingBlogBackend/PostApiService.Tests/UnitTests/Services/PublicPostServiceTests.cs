using MockQueryable;
using PostApiService.Infrastructure.Common;
using PostApiService.Infrastructure.Constants;
using PostApiService.Interfaces;
using PostApiService.Models.Dto.Requests;
using PostApiService.Models.Dto.Response;
using PostApiService.Repositories;
using PostApiService.Services;

namespace PostApiService.Tests.UnitTests
{
    public class PublicPostServiceTests
    {
        private readonly IPostRepository _mockRepository;
        private readonly IPublicCategoryService _mockCategoryService;
        private readonly ISnippetGeneratorService _mockSnippetGenerator;
        private readonly ICacheService _mockCacheService;
        private readonly PublicPostService _postService;

        public PublicPostServiceTests()
        {
            _mockRepository = Substitute.For<IPostRepository>();
            _mockCategoryService = Substitute.For<IPublicCategoryService>();
            _mockSnippetGenerator = Substitute.For<ISnippetGeneratorService>();
            _mockCacheService = Substitute.For<ICacheService>();

            _postService = new PublicPostService(
                _mockRepository,
                _mockCategoryService,
                _mockSnippetGenerator,
                _mockCacheService);
        }

        [Theory]
        [InlineData(1, 2, 2, 5)]
        [InlineData(3, 2, 1, 5)]
        public async Task GetPostsPagedAsync_Pagination_ShouldReturnCorrectSubsets(
    int page, int size, int expectedItemsCount, int totalInDb)
        {
            // Arrange
            var dto = new PublicPostQueryDto(
                SearchTerm: null,
                CategorySlug: null,
                PageNumber: page,
                PageSize: size
            );

            var expectedKey = CacheConstants.PublicPostsPaged(null, page, size);
            var categories = TestDataHelper.GetCulinaryCategories();

            string[] authorIds = new[] { TestUserData.AdminId, TestUserData.ContributorId };
            var posts = TestDataHelper.GetPostsWithComments(totalInDb, categories, authorIds: authorIds, generateIds: true);
            var mockQuery = posts.AsQueryable().BuildMock();

            _mockCacheService.GetAsync<PagedResult<PostListDto>>(expectedKey, Arg.Any<CancellationToken>())
                .Returns((PagedResult<PostListDto>?)null);
            _mockRepository.GetPublicFilteredPosts(null, true, null).Returns(mockQuery);

            // Act
            var result = await _postService.GetPostsPagedAsync(dto);

            // Assert
            Assert.True(result.IsSuccess);

            var data = Assert.IsType<PagedResult<PostListDto>>(result.Value);

            Assert.Equal(expectedItemsCount, data.Items.Count());
            Assert.Equal(totalInDb, data.TotalCount);

            Assert.All(data.Items, item =>
            {
                Assert.False(string.IsNullOrEmpty(item.PreviewImageUrl));
                Assert.NotNull(item.PreviewImageAlt);
            });

            await _mockCacheService.Received(1).GetAsync<PagedResult<PostListDto>>(expectedKey, Arg.Any<CancellationToken>());
            await _mockCacheService.Received(1).SetAsync(
                expectedKey,
                Arg.Any<PagedResult<PostListDto>>(),
                CacheConstants.Ttl.PublicPostsPaged,
                Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task GetPostsPagedAsync_SearchMode_ShouldReturnSearchPostListDto()
        {
            // Arrange
            const string SearchTerm = "pizza";
            var dto = new PublicPostQueryDto(
                SearchTerm: SearchTerm,
                CategorySlug: null,
                PageNumber: 1,
                PageSize: 10
            );

            var categories = TestDataHelper.GetCulinaryCategories();

            string[] authorIds = new[] { TestUserData.AdminId, TestUserData.ContributorId };
            var posts = TestDataHelper.GetPostsWithComments(3, categories, authorIds: authorIds);
            var mockQuery = posts.AsQueryable().BuildMock();

            _mockRepository.GetPublicFilteredPosts(SearchTerm, true, null).Returns(mockQuery);
            _mockSnippetGenerator.CreateSnippet(Arg.Any<string>(), SearchTerm, 100).Returns("...pizza...");

            // Act
            var result = await _postService.GetPostsPagedAsync(dto);

            // Assert
            Assert.True(result.IsSuccess);

            var data = Assert.IsType<PagedSearchResult<SearchPostListDto>>(result.Value);
            Assert.Equal(SearchTerm, data.AppliedFilters.Search);
            Assert.All(data.Items, item => Assert.NotEmpty(item.SearchSnippet!));

            await _mockCacheService.DidNotReceive().GetAsync<PagedResult<PostListDto>>(
                Arg.Any<string>(),
                Arg.Any<CancellationToken>());
            await _mockCacheService.DidNotReceive().SetAsync(
                Arg.Any<string>(),
                Arg.Any<PagedResult<PostListDto>>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task GetPostsPagedAsync_CategoryMode_ShouldCheckExistenceAndReturnPosts()
        {
            // Arrange
            const string CategorySlug = "cooking";
            const string CategoryName = "Cooking Recipes";

            var dto = new PublicPostQueryDto(
                SearchTerm: null,
                CategorySlug: CategorySlug,
                PageNumber: 1,
                PageSize: 10
            );

            var expectedKey = CacheConstants.PublicPostsPaged(CategorySlug, 1, 10);

            _mockCategoryService.GetNameBySlugAsync(CategorySlug, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<string?>(CategoryName));
            _mockCacheService.GetAsync<PagedResult<PostListDto>>(expectedKey, Arg.Any<CancellationToken>())
                .Returns((PagedResult<PostListDto>?)null);

            var mockQuery = new List<Post>().AsQueryable().BuildMock();
            _mockRepository.GetPublicFilteredPosts(null, true, CategorySlug).Returns(mockQuery);

            // Act
            var result = await _postService.GetPostsPagedAsync(dto);

            // Assert
            var data = Assert.IsType<PagedResult<PostListDto>>(result.Value);

            Assert.NotNull(data.AppliedFilters);
            Assert.Equal(CategoryName, data.AppliedFilters.CategoryName);
            Assert.Null(data.AppliedFilters.Search);

            Assert.True(result.IsSuccess);
            await _mockCategoryService.Received(1).GetNameBySlugAsync(CategorySlug, Arg.Any<CancellationToken>());
            await _mockCacheService.Received(1).GetAsync<PagedResult<PostListDto>>(expectedKey, Arg.Any<CancellationToken>());
            await _mockCacheService.Received(1).SetAsync(
                expectedKey,
                Arg.Any<PagedResult<PostListDto>>(),
                CacheConstants.Ttl.PublicPostsPaged,
                Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task GetPostsPagedAsync_ShouldReturnCachedResult_WhenCacheHit()
        {
            // Arrange
            var dto = new PublicPostQueryDto(
                SearchTerm: null,
                CategorySlug: "  Cooking ",
                PageNumber: 1,
                PageSize: 10
            );
            var expectedKey = CacheConstants.PublicPostsPaged("cooking", 1, 10);
            var cachedResult = new PagedResult<PostListDto>(
                Items: Array.Empty<PostListDto>(),
                AppliedFilters: new AppliedFiltersDto(null, "Cooking"),
                TotalCount: 0,
                PageNumber: 1,
                PageSize: 10
            );

            _mockCacheService.GetAsync<PagedResult<PostListDto>>(expectedKey, Arg.Any<CancellationToken>())
                .Returns(cachedResult);

            // Act
            var result = await _postService.GetPostsPagedAsync(dto);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Same(cachedResult, result.Value);

            await _mockCacheService.Received(1).GetAsync<PagedResult<PostListDto>>(expectedKey, Arg.Any<CancellationToken>());
            _mockRepository.DidNotReceive().GetPublicFilteredPosts(
                Arg.Any<string?>(),
                Arg.Any<bool>(),
                Arg.Any<string?>());
            await _mockCacheService.DidNotReceive().SetAsync(
                Arg.Any<string>(),
                Arg.Any<PagedResult<PostListDto>>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task GetPostsPagedAsync_InvalidCategory_ShouldReturnNotFound()
        {
            // Arrange
            const string FakeCategory = "fake-cat";
            var dto = new PublicPostQueryDto(
                SearchTerm: null,
                CategorySlug: FakeCategory,
                PageNumber: 1,
                PageSize: 10
            );

            _mockCategoryService.GetNameBySlugAsync(FakeCategory, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<string?>(null));

            // Act
            var result = await _postService.GetPostsPagedAsync(dto);

            // Assert            
            Assert.False(result.IsSuccess);
            Assert.Equal(PostM.Errors.CategoryNotFoundCode, result.ErrorCode);
        }

        [Theory]
        [InlineData("valid-category", "<h1></h1>")]
        [InlineData("   ", "valid-slug")]
        [InlineData("valid-category", "   ")]
        [InlineData("  ", "  ")]
        public async Task GetPostBySlugAsync_ShouldReturnInvalid_WhenSlugOrCategoryIsEmptyAfterCleaning(
            string category,
            string slug)
        {
            // Arrange
            var dto = new PostRequestBySlug { Category = category, Slug = slug };

            // Act
            var result = await _postService.GetPostBySlugAsync(dto);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(ResultStatus.Invalid, result.Status);
            Assert.Equal(PostM.Errors.SlugAndCategoryRequired, result.Message);
            Assert.Equal(PostM.Errors.SlugAndCategoryRequiredCode, result.ErrorCode);

            await _mockCacheService.DidNotReceive().GetAsync<PostDetailsDto>(
                Arg.Any<string>(),
                Arg.Any<CancellationToken>());
            await _mockRepository.DidNotReceive().GetPostDetailsBySlugAsync(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<bool>(),
                Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task GetPostBySlugAsync_ShouldReturnCachedPost_WhenCacheHit()
        {
            // Arrange
            var dto = new PostRequestBySlug
            {
                Category = "  <b>PASTA</b>  ",
                Slug = "  Classic-Carbonara<br/>  "
            };
            var expectedKey = CacheConstants.PostBySlug("pasta", "classic-carbonara");
            var cachedDto = CreateSamplePostDetailsDto(id: 42, slug: "classic-carbonara", categorySlug: "pasta");

            _mockCacheService.GetAsync<PostDetailsDto>(expectedKey, Arg.Any<CancellationToken>())
                .Returns(cachedDto);

            // Act
            var result = await _postService.GetPostBySlugAsync(dto);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(ResultStatus.Success, result.Status);
            Assert.Equal(cachedDto, result.Value);

            await _mockCacheService.Received(1).GetAsync<PostDetailsDto>(expectedKey, Arg.Any<CancellationToken>());
            await _mockRepository.DidNotReceive().GetPostDetailsBySlugAsync(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<bool>(),
                Arg.Any<CancellationToken>());
            await _mockCacheService.DidNotReceive().SetAsync(
                Arg.Any<string>(),
                Arg.Any<PostDetailsDto>(),
                Arg.Any<TimeSpan>(),
                Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task GetPostBySlugAsync_ShouldReturnNotFound_WhenRepositoryReturnsNull()
        {
            // Arrange
            var dto = new PostRequestBySlug { Category = "desserts", Slug = "missing-post" };
            var expectedKey = CacheConstants.PostBySlug("desserts", "missing-post");
            using var cts = new CancellationTokenSource();

            _mockCacheService.GetAsync<PostDetailsDto>(expectedKey, cts.Token)
                .Returns((PostDetailsDto?)null);

            _mockRepository.GetPostDetailsBySlugAsync(
                    "missing-post",
                    "desserts",
                    true,
                    cts.Token)
                .Returns((PostDetailsDto?)null);

            // Act
            var result = await _postService.GetPostBySlugAsync(dto, cts.Token);

            // Assert
            Assert.False(result.IsSuccess);
            Assert.Equal(ResultStatus.NotFound, result.Status);
            Assert.Equal(PostM.Errors.PostNotFoundByPath, result.Message);
            Assert.Equal(PostM.Errors.PostNotFoundByPathCode, result.ErrorCode);

            await _mockRepository.Received(1).GetPostDetailsBySlugAsync(
                "missing-post",
                "desserts",
                true,
                cts.Token);
            await _mockCacheService.DidNotReceive().SetAsync(
                Arg.Any<string>(),
                Arg.Any<PostDetailsDto>(),
                Arg.Any<TimeSpan>(),
                Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task GetPostBySlugAsync_ShouldNormalizeInputsAndReturnSuccess_WhenPostExists()
        {
            // Arrange
            var dto = new PostRequestBySlug
            {
                Category = "  <b>PASTA</b>  ",
                Slug = "  Classic-Carbonara<br/>  "
            };
            var expectedKey = CacheConstants.PostBySlug("pasta", "classic-carbonara");
            var expectedDto = CreateSamplePostDetailsDto(id: 42, slug: "classic-carbonara", categorySlug: "pasta");

            _mockCacheService.GetAsync<PostDetailsDto>(expectedKey, Arg.Any<CancellationToken>())
                .Returns((PostDetailsDto?)null);

            _mockRepository.GetPostDetailsBySlugAsync(
                    "classic-carbonara",
                    "pasta",
                    true,
                    Arg.Any<CancellationToken>())
                .Returns(expectedDto);

            // Act
            var result = await _postService.GetPostBySlugAsync(dto);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(ResultStatus.Success, result.Status);
            Assert.NotNull(result.Value);
            Assert.Equal(42, result.Value!.Id);
            Assert.Equal("classic-carbonara", result.Value.Slug);
            Assert.Equal("pasta", result.Value.CategorySlug);
            Assert.Equal(3, result.Value.CommentCount);

            await _mockRepository.Received(1).GetPostDetailsBySlugAsync(
                "classic-carbonara",
                "pasta",
                true,
                Arg.Any<CancellationToken>());
            await _mockCacheService.Received(1).SetAsync(
                expectedKey,
                expectedDto,
                CacheConstants.Ttl.PostDetails,
                Arg.Any<CancellationToken>());
        }

        private static PostDetailsDto CreateSamplePostDetailsDto(int id, string slug, string categorySlug) =>
            new(
                Id: id,
                Title: "Classic Carbonara",
                Description: "Creamy Roman classic",
                Content: "<p>Steps...</p>",
                PreviewImageUrl: "https://example.com/carbonara.jpg",
                PreviewImageAlt: "Carbonara",
                Author: "Chef",
                Slug: slug,
                MetaTitle: "Classic Carbonara",
                MetaDescription: "Creamy Roman classic",
                Category: "Pasta",
                CategorySlug: categorySlug,
                CreatedAt: new DateTime(2026, 1, 10, 12, 0, 0, DateTimeKind.Utc),
                UpdatedAt: null,
                CommentCount: 3
            );
    }
}
