using PostApiService.Infrastructure.Common;
using PostApiService.Infrastructure.Constants;
using PostApiService.Interfaces;
using PostApiService.Models.Dto.Response;
using PostApiService.Repositories;
using PostApiService.Services;
using System.Linq.Expressions;

namespace PostApiService.Tests.UnitTests.Services
{
    public class PublicCategoryServiceTests
    {
        private readonly ICategoryRepository _mockCategoryRepo;

        private readonly ICacheService _mockCacheService;
        private readonly PublicCategoryService _categoryService;

        public PublicCategoryServiceTests()
        {
            _mockCategoryRepo = Substitute.For<ICategoryRepository>();
            _mockCacheService = Substitute.For<ICacheService>();
            _categoryService = new PublicCategoryService(_mockCategoryRepo, _mockCacheService);
        }

        [Fact]
        public async Task ExistsAsync_ShouldReturnSuccessWithTrue_IfCategoryExists()
        {
            // Arrange
            const int CategoryId = 1;
            _mockCategoryRepo.AnyAsync(Arg.Any<Expression<Func<Category, bool>>>(), Arg.Any<CancellationToken>())
                           .Returns(true);

            // Act
            var result = await _categoryService.ExistsAsync(CategoryId);

            // Assert
            Assert.True(result);

            await _mockCategoryRepo.Received(1).AnyAsync
                (Arg.Any<Expression<Func<Category, bool>>>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task ExistsBySlugAsync_ShouldReturnSuccessWithTrue_IfCategoryExists()
        {
            // Arrange
            const string Slug = "existent-slug";
            _mockCategoryRepo.AnyAsync(Arg.Any<Expression<Func<Category, bool>>>(), Arg.Any<CancellationToken>())
                           .Returns(true);

            // Act
            var result = await _categoryService.ExistsBySlugAsync(Slug);

            // Assert
            Assert.True(result);

            await _mockCategoryRepo.Received(1).AnyAsync
                (Arg.Any<Expression<Func<Category, bool>>>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task ExistsBySlugAsync_ShouldReturnFalse_IfCategoryDoesNotExist()
        {
            // Arrange
            const string Slug = "non-existent-slug";
            _mockCategoryRepo.AnyAsync(Arg.Any<Expression<Func<Category, bool>>>(), Arg.Any<CancellationToken>())
                           .Returns(false);

            // Act
            var result = await _categoryService.ExistsBySlugAsync(Slug);

            // Assert
            Assert.False(result);

            await _mockCategoryRepo.Received(1).AnyAsync
                (Arg.Any<Expression<Func<Category, bool>>>(), Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task GetAllCategoriesAsync_ShouldReturnListWithAllCategories()
        {
            // Arrange
            var categories = TestDataHelper.GetCulinaryCategories();
            _mockCategoryRepo.GetAllAsync(Arg.Any<CancellationToken>()).Returns(categories);

            // Act
            var result = await _categoryService.GetAllCategoriesAsync();

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(ResultStatus.Success, result.Status);
            Assert.NotNull(result.Value);
            Assert.Equal(categories.Count, result.Value.Count);

            Assert.Equal(categories[0].Name, result.Value[0].Name);
            Assert.Equal(categories[0].Id, result.Value[0].Id);

            await _mockCategoryRepo.Received(1).GetAllAsync(Arg.Any<CancellationToken>());

            await _mockCacheService.Received(1).SetAsync(
                CacheConstants.AllCategoriesKey,
                Arg.Any<List<CategoryDto>>(),
                CacheConstants.Ttl.Categories,
                Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task GetAllCategoriesAsync_ShouldReturnEmptyList_WhenNoCategoriesExist()
        {
            // Arrange
            _mockCategoryRepo.GetAllAsync(Arg.Any<CancellationToken>()).Returns(new List<Category>());

            // Act
            var result = await _categoryService.GetAllCategoriesAsync();

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(ResultStatus.Success, result.Status);
            Assert.Empty(result.Value!);

            await _mockCategoryRepo.Received(1).GetAllAsync(Arg.Any<CancellationToken>());

            await _mockCacheService.Received(1).SetAsync(
                CacheConstants.AllCategoriesKey,
                Arg.Any<List<CategoryDto>>(),
                CacheConstants.Ttl.Categories,
                Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task GetAllCategoriesAsync_ShouldReturnCachedCategories_WhenCacheHit()
        {
            // Arrange
            var cachedDtos = new List<CategoryDto>
            {
                new(1, "Soups", "soups")
            };

            _mockCacheService
                .GetAsync<List<CategoryDto>>(CacheConstants.AllCategoriesKey, Arg.Any<CancellationToken>())
                .Returns(cachedDtos);

            // Act
            var result = await _categoryService.GetAllCategoriesAsync();

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(ResultStatus.Success, result.Status);
            Assert.NotNull(result.Value);
            Assert.Single(result.Value);
            Assert.Equal("Soups", result.Value[0].Name);

            await _mockCategoryRepo.DidNotReceive().GetAllAsync(Arg.Any<CancellationToken>());
            await _mockCacheService.DidNotReceive().SetAsync(
                Arg.Any<string>(),
                Arg.Any<List<CategoryDto>>(),
                Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task GetSlugByIdAsync_ShouldReturnSlug_WhenCategoryExists()
        {
            // Arrange
            const int categoryId = 1;
            const string expectedSlug = "soups";
            using var cts = new CancellationTokenSource();

            _mockCategoryRepo.GetSlugByIdAsync(categoryId, cts.Token)
                .Returns(expectedSlug);

            // Act
            var result = await _categoryService.GetSlugByIdAsync(categoryId, cts.Token);

            // Assert
            Assert.Equal(expectedSlug, result);
            await _mockCategoryRepo.Received(1).GetSlugByIdAsync(categoryId, cts.Token);
        }

        [Fact]
        public async Task GetSlugByIdAsync_ShouldReturnNull_WhenCategoryNotFoundOrIdIsNull()
        {
            // Arrange
            _mockCategoryRepo.GetSlugByIdAsync(null, Arg.Any<CancellationToken>())
                .Returns((string?)null);

            // Act
            var result = await _categoryService.GetSlugByIdAsync(null);

            // Assert
            Assert.Null(result);
            await _mockCategoryRepo.Received(1).GetSlugByIdAsync(null, Arg.Any<CancellationToken>());
        }
    }
}
