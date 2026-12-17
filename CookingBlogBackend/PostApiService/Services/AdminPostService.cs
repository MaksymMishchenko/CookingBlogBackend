using PostApiService.Helper;
using PostApiService.Infrastructure.Constants;
using PostApiService.Infrastructure.Services;
using PostApiService.Interfaces;
using PostApiService.Models.Dto.Requests;
using PostApiService.Models.Dto.Response;
using PostApiService.Repositories;

namespace PostApiService.Services
{
    public class AdminPostService : AdminBaseService, IAdminPostService
    {
        private readonly IPostRepository _postRepository;
        private readonly IPostImageRepository _postImageRepository;

        private readonly IHtmlSanitizationService _sanitizer;

        private readonly IPublicCategoryService _categoryService;

        private readonly IFileStorageService _fileStorageService;

        private readonly ICacheService _cacheService;

        public AdminPostService(IPostRepository postRepository,
            IPostImageRepository postImageRepository,
            IWebContext webContext,
            IHtmlSanitizationService sanitizer,
            IPublicCategoryService categoryService,
            IFileStorageService fileStorageService,
            ICacheService cacheService) : base(webContext)
        {
            _postRepository = postRepository;
            _postImageRepository = postImageRepository;
            _sanitizer = sanitizer;
            _categoryService = categoryService;
            _fileStorageService = fileStorageService;
            _cacheService = cacheService;
        }

        private async Task SyncContentImagesAsync(
            int postId,
            IReadOnlyCollection<string> imageUrls,
            CancellationToken ct)
        {
            if (imageUrls.Count == 0)
            {
                return;
            }

            var unattachedImages = await _postImageRepository.GetUnattachedByUrlsAsync(imageUrls, ct);

            if (unattachedImages.Count == 0)
            {
                return;
            }

            foreach (var image in unattachedImages)
            {
                image.PostId = postId;
            }

            await _postImageRepository.SaveChangesAsync(ct);
        }

        private async Task DetachContentImagesAsync(
            int postId,
            IReadOnlyCollection<string>? keepUrls,
            CancellationToken ct)
        {
            var attachedImages = await _postImageRepository.GetByPostIdAsync(postId, ct);
            if (attachedImages.Count == 0)
            {
                return;
            }

            var urlSet = keepUrls?.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var hasDetached = false;

            foreach (var image in attachedImages)
            {
                if (urlSet == null || !urlSet.Contains(image.Url))
                {
                    image.PostId = null;
                    hasDetached = true;
                }
            }

            if (hasDetached)
            {
                await _postImageRepository.SaveChangesAsync(ct);
            }
        }

        private static string? NormalizeCachePart(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.StripHtml().Trim().ToLowerInvariant();

        private async Task InvalidatePostCacheAsync(
            string? oldCategorySlug,
            string? oldPostSlug,
            string? newCategorySlug,
            string? newPostSlug,
            CancellationToken ct)
        {
            if (!string.IsNullOrWhiteSpace(oldCategorySlug) && !string.IsNullOrWhiteSpace(oldPostSlug))
            {
                await _cacheService.RemoveAsync(CacheConstants.PostBySlug(oldCategorySlug, oldPostSlug), ct);
            }

            bool pathChanged =
                !string.Equals(newCategorySlug, oldCategorySlug, StringComparison.Ordinal) ||
                !string.Equals(newPostSlug, oldPostSlug, StringComparison.Ordinal);

            if (pathChanged &&
                !string.IsNullOrWhiteSpace(newCategorySlug) &&
                !string.IsNullOrWhiteSpace(newPostSlug))
            {
                await _cacheService.RemoveAsync(CacheConstants.PostBySlug(newCategorySlug, newPostSlug), ct);
            }
        }

        /// <summary>
        /// Retrieves a paginated list of posts specifically for the administrative dashboard.
        /// Includes extended metadata such as update timestamps, publication status, and authorship.
        /// Supports full-text search, filtering by category, filtering by activity status, and sorting.
        /// </summary>
        public async Task<Result<PagedResult<AdminPostListDto>>> GetAdminPostsPagedAsync(
            AdminPostQueryDto postQuery, CancellationToken ct = default)
        {
            var accessError = ValidateAdminOrContributor<PagedResult<AdminPostListDto>>();
            if (accessError != null) return accessError;

            var userId = WebContext!.UserId;
            bool isAdmin = WebContext.IsAdmin;

            var updatedQuery = isAdmin
                 ? postQuery
                 : postQuery with { AuthorId = userId };

            string? categoryName = null;

            if (updatedQuery.CategoryId.HasValue)
            {
                categoryName = await _categoryService.GetNameByIdAsync(updatedQuery.CategoryId.Value, ct);

                if (categoryName == null)
                {
                    return NotFound<PagedResult<AdminPostListDto>>(CategoryM.Errors.CategoryNotFound, PostM.Errors.CategoryNotFoundCode);
                }
            }

            var query = _postRepository.GetAdminFilteredAndSortedPosts(
                updatedQuery.SearchTerm,
                updatedQuery.OnlyActive,
                updatedQuery.CategoryId,
                updatedQuery.SortBy,
                updatedQuery.SortDirection,
                updatedQuery.AuthorId
            );

            var appliedFilters = new AppliedFilters(
              SearchTerm: postQuery.SearchTerm,
              CategoryName: categoryName
            );

            var result = await GetPagedDataAsync(query, appliedFilters, postQuery.PageNumber, postQuery.PageSize,
                PostMappingExtensions.ToAdminPostListDto, ct);

            return Success(result);
        }

        /// <summary>
        /// Retrieves detailed information for a specific post by its identifier for administrative use.
        /// </summary>       
        public async Task<Result<PostAdminDetailsDto>> GetPostByIdAsync(int postId, CancellationToken ct = default)
        {
            var accessError = ValidateAdminOrContributor<PostAdminDetailsDto>();
            if (accessError != null) return accessError;

            var userId = WebContext!.UserId;
            bool isAdmin = WebContext!.IsAdmin;

            var postDto = await _postRepository.AsQueryable()
                .Where(p => p.Id == postId)
                .Select(PostMappingExtensions.ToAdminDetailsDto)
                .FirstOrDefaultAsync(ct);

            if (postDto == null)
            {
                Log.Warning(Posts.NotFound, postId);

                return NotFound<PostAdminDetailsDto>
                    (PostM.Errors.PostNotFound, PostM.Errors.PostNotFoundCode);
            }

            if (!isAdmin && postDto.AuthorId != userId)
            {
                return Forbidden<PostAdminDetailsDto>();
            }

            return Success(postDto);
        }

        /// <summary>
        /// Adds a new post to the database.
        /// </summary>        
        public async Task<Result<PostAdminDetailsDto>> AddPostAsync(PostCreateDto postDto, CancellationToken ct = default)
        {
            var accessError = ValidateAdminOrContributor<PostAdminDetailsDto>();
            if (accessError != null) return accessError;

            var userId = WebContext!.UserId!;
            var categoryId = postDto.CategoryId!.Value;

            var sanitizedContent = _sanitizer.SanitizePost(postDto.Content);

            if (!string.Equals(postDto.Content, sanitizedContent, StringComparison.Ordinal))
            {
                var traceContent = postDto.Content.Truncate(500);
                Log.Warning(Security.XssDetectedOnPostCreate, postDto.Title, userId, WebContext.IpAddress, traceContent);
            }

            if (string.IsNullOrWhiteSpace(sanitizedContent))
            {
                return Invalid<PostAdminDetailsDto>(PostM.Errors.Empty, PostM.Errors.EmptyCode);
            }

            var cleanTitle = postDto.Title.StripHtml();
            var cleanSlug = postDto.Slug.StripHtml();

            var uniquenessError = await ValidatePostUniquenessAsync<PostAdminDetailsDto>(
                _postRepository, cleanTitle, cleanSlug, ct);

            if (uniquenessError != null) return uniquenessError;

            var categoryExists = await _categoryService.ExistsAsync(categoryId, ct);

            if (!categoryExists)
            {
                Log.Warning(Posts.CategoryNotFound, categoryId);

                return NotFound<PostAdminDetailsDto>
                    (CategoryM.Errors.CategoryNotFound, PostM.Errors.CategoryNotFoundCode);
            }

            var imageResult = await _fileStorageService.SavePostPreviewAsync(postDto.PreviewImage!, cleanSlug);

            if (!imageResult.IsSuccess)
            {
                return Invalid<PostAdminDetailsDto>(imageResult.Message!, imageResult.ErrorCode);
            }

            string previewImageUrl = imageResult.Value!;

            var postEntity = postDto.ToEntity(sanitizedContent, userId, previewImageUrl);

            await _postRepository.AddAsync(postEntity, ct);
            await _postRepository.SaveChangesAsync(ct);

            Log.Information(Posts.Created, postEntity.Title, postEntity.Id);

            var contentImageUrls = HtmlContentImageExtractor.ExtractImageUrls(sanitizedContent);
            await SyncContentImagesAsync(postEntity.Id, contentImageUrls, ct);

            var createdPost = await _postRepository.GetByIdWithAuthorsAsync(postEntity.Id, ct);

            if (createdPost == null)
            {
                return NotFound<PostAdminDetailsDto>(PostM.Errors.PostNotFound, PostM.Errors.PostNotFoundCode);
            }

            var responseDto = createdPost.MapToAdminDto();

            return Success(responseDto, PostM.Success.PostAddedSuccessfully);
        }

        /// <summary>
        /// Updates an existing post with the provided data.        
        /// </summary>        
        public async Task<Result<PostAdminDetailsDto>> UpdatePostAsync
            (int postId, PostUpdateDto postDto, CancellationToken ct = default)
        {
            var accessError = ValidateAdminOrContributor<PostAdminDetailsDto>();
            if (accessError != null) return accessError;

            var userId = WebContext!.UserId;
            bool isAdmin = WebContext!.IsAdmin;
            var categoryId = postDto.CategoryId!.Value;

            var sanitizedContent = _sanitizer.SanitizePost(postDto.Content);

            if (!string.Equals(postDto.Content, sanitizedContent, StringComparison.Ordinal))
            {
                var traceContent = postDto.Content.Truncate(500);
                Log.Warning(Security.XssDetectedOnPostUpdate, postId, userId, WebContext.IpAddress, traceContent);
            }

            if (string.IsNullOrWhiteSpace(sanitizedContent))
            {
                return Invalid<PostAdminDetailsDto>(PostM.Errors.Empty, PostM.Errors.EmptyCode);
            }

            var postEntity = await _postRepository.GetByIdWithAuthorsAsync(postId, ct);

            if (postEntity == null)
            {
                Log.Warning(Posts.NotFound, postId);

                return NotFound<PostAdminDetailsDto>(PostM.Errors.PostNotFound, PostM.Errors.PostNotFoundCode);
            }

            if (!isAdmin && postEntity.AuthorId != userId)
            {
                Log.Warning(Security.UnauthorizedPostAccessAttempt, userId, postId, postEntity.AuthorId, WebContext.IpAddress);
                return Forbidden<PostAdminDetailsDto>();
            }

            var cleanTitle = postDto.Title.StripHtml();
            var cleanSlug = postDto.Slug.StripHtml();

            var uniquenessError = await ValidatePostUniquenessAsync<PostAdminDetailsDto>(
                _postRepository, cleanTitle, cleanSlug, ct, postId);

            if (uniquenessError != null) return uniquenessError;

            if (postEntity.CategoryId != categoryId)
            {
                var categoryExists = await _categoryService.ExistsAsync(categoryId, ct);
                if (!categoryExists)
                {
                    Log.Warning(Posts.CategoryNotFound, categoryId);

                    return NotFound<PostAdminDetailsDto>
                        (CategoryM.Errors.CategoryNotFound, PostM.Errors.CategoryNotFoundCode);
                }
            }

            string? oldPreviewUrl = null;
            string? newPreviewUrl = null;

            if (postDto.PreviewImage is not null)
            {
                var imageResult = await _fileStorageService.SavePostPreviewAsync(postDto.PreviewImage, cleanSlug);

                if (!imageResult.IsSuccess)
                {
                    return Invalid<PostAdminDetailsDto>(imageResult.Message!, imageResult.ErrorCode);
                }

                oldPreviewUrl = postEntity.PreviewImageUrl;
                newPreviewUrl = imageResult.Value!;
            }

            var oldPostSlug = NormalizeCachePart(postEntity.Slug);
            var oldCategoryId = postEntity.CategoryId;
            var oldCategorySlug = NormalizeCachePart(
                await _categoryService.GetSlugByIdAsync(oldCategoryId, ct));

            postDto.UpdateEntity(postEntity, sanitizedContent, newPreviewUrl);
            await _postRepository.SaveChangesAsync(ct);

            if (!string.IsNullOrWhiteSpace(oldPreviewUrl))
            {
                var deleteResult = await _fileStorageService.DeleteByUrlAsync(oldPreviewUrl);

                if (!deleteResult.IsSuccess)
                {
                    Log.Warning(Posts.OldPreviewNotDeleted, postEntity.Id, oldPreviewUrl);
                }
            }

            var contentImageUrls = HtmlContentImageExtractor.ExtractImageUrls(sanitizedContent);
            await DetachContentImagesAsync(postEntity.Id, contentImageUrls, ct);
            await SyncContentImagesAsync(postEntity.Id, contentImageUrls, ct);

            var newPostSlug = NormalizeCachePart(postEntity.Slug);
            var newCategorySlug = postEntity.CategoryId == oldCategoryId
                ? oldCategorySlug
                : NormalizeCachePart(await _categoryService.GetSlugByIdAsync(postEntity.CategoryId, ct));

            await InvalidatePostCacheAsync(
                oldCategorySlug,
                oldPostSlug,
                newCategorySlug,
                newPostSlug,
                ct);

            Log.Information(Posts.Updated, postEntity.Title, postEntity.Id);

            var responseDto = postEntity.MapToAdminDto();

            return Success(responseDto, PostM.Success.PostUpdatedSuccessfully);
        }

        /// <summary>
        /// Deletes a post from the database by the specified post ID.
        /// </summary>        
        public async Task<Result> DeletePostAsync(int postId, CancellationToken ct = default)
        {
            var accessError = ValidateAdminOrContributor();
            if (accessError != null) return accessError;

            var userId = WebContext!.UserId;
            bool isAdmin = WebContext!.IsAdmin;

            var existingPost = await _postRepository.GetByIdAsync(postId, ct);

            if (existingPost == null)
            {
                return NotFound(PostM.Errors.PostNotFound, PostM.Errors.PostNotFoundCode);
            }

            if (!isAdmin && existingPost.AuthorId != userId)
            {
                Log.Warning(Security.UnauthorizedPostAccessAttempt, userId, postId, existingPost.AuthorId, WebContext.IpAddress);
                return Forbidden();
            }

            var postSlug = NormalizeCachePart(existingPost.Slug);
            var categorySlug = NormalizeCachePart(existingPost.Category?.Slug);
            var imageUrl = existingPost.PreviewImageUrl;

            await DetachContentImagesAsync(postId, null, ct);

            await _postRepository.DeleteAsync(existingPost, ct);
            await _postRepository.SaveChangesAsync(ct);

            if (!string.IsNullOrWhiteSpace(categorySlug) && !string.IsNullOrWhiteSpace(postSlug))
            {
                await _cacheService.RemoveAsync(CacheConstants.PostBySlug(categorySlug, postSlug), ct);
            }

            Log.Information(Posts.Deleted, postId);

            if (!string.IsNullOrWhiteSpace(imageUrl))
            {
                var deleteImageResult = await _fileStorageService.DeleteByUrlAsync(imageUrl);

                if (!deleteImageResult.IsSuccess)
                {
                    Log.Warning(Posts.PreviewNotDeletedAfterPostDelete, postId, imageUrl);
                }
            }

            return Success(PostM.Success.PostDeletedSuccessfully);
        }
    }
}