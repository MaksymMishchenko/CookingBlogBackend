using PostApiService.Helper;
using PostApiService.Infrastructure.Constants;
using PostApiService.Infrastructure.Services;
using PostApiService.Interfaces;
using PostApiService.Models.Dto.Response;
using PostApiService.Repositories;

namespace PostApiService.Services
{
    public class CommentService : AuthorizedServiceBase, ICommentService
    {
        private readonly ICommentRepository _commentRepository;
        private readonly IHtmlSanitizationService _sanitizer;
        private readonly IPostRepository _postRepository;
        private readonly ICacheService _cacheService;

        public CommentService(ICommentRepository commentRepository,
            IHtmlSanitizationService sanitizer,
            IPostRepository postRepository,
            ICacheService cacheService,
            IWebContext webContext) : base(webContext)
        {
            _commentRepository = commentRepository;
            _sanitizer = sanitizer;
            _postRepository = postRepository;
            _cacheService = cacheService;
        }

        private async Task<long> GetCommentsVersionAsync(int postId, CancellationToken ct)
        {
            var versionKey = CacheConstants.CommentsVersion(postId);
            var version = await _cacheService.GetAsync<long?>(versionKey, ct);
            return version is > 0 ? version.Value : 1;
        }

        private async Task BumpCommentsVersionAsync(int postId, CancellationToken ct)
        {
            var versionKey = CacheConstants.CommentsVersion(postId);
            var current = await GetCommentsVersionAsync(postId, ct);
            await _cacheService.SetAsync(versionKey, current + 1, CacheConstants.Ttl.CommentsVersion, ct);
        }

        /// <summary>
        /// Retrieves a stream of comments for a specific post using cursor-based pagination (Infinite Scroll).
        /// </summary>        
        public async Task<Result<CommentScrollResponse<CommentDto>>> GetCommentsByPostIdAsync(
            int postId,
            int? lastId = null,
            int pageSize = 5,
            CancellationToken ct = default)
        {
            var activePost = await _postRepository.IsPostActiveAsync(postId, ct);
            if (!activePost)
            {
                return NotFound<CommentScrollResponse<CommentDto>>(
                    PostM.Errors.PostNotFound,
                    PostM.Errors.PostNotFoundCode);
            }

            var version = await GetCommentsVersionAsync(postId, ct);
            var cacheKey = CacheConstants.CommentsByPost(postId, version, lastId, pageSize);

            var cached = await _cacheService.GetAsync<CommentScrollResponse<CommentDto>>(cacheKey, ct);
            if (cached is not null)
            {
                return Success(cached);
            }

            var parentQuery = _commentRepository.GetQueryByPostId(postId)
                .Where(c => c.ParentId == null);

            if (lastId.HasValue && lastId.Value > 0)
            {
                parentQuery = parentQuery.Where(c => c.Id < lastId.Value);
            }

            var totalCount = await parentQuery.CountAsync(ct);

            var parents = await parentQuery
                .OrderByDescending(c => c.Id)
                .Take(pageSize + 1)
                .Select(c => new
                {
                    c.Id,
                    c.Content,
                    Author = c.User != null ? c.User.UserName ?? "Unknown" : "Unknown",
                    c.CreatedAt,
                    c.UserId,
                    c.ParentId,
                    c.IsDeleted
                })
                .ToListAsync(ct);

            bool hasNextPage = parents.Count > pageSize;
            if (hasNextPage)
            {
                parents.RemoveAt(parents.Count - 1);
            }

            var flatResult = new List<CommentDto>();

            if (parents.Count > 0)
            {
                var parentIds = parents.Select(p => p.Id).ToList();
                var parentAuthorById = parents.ToDictionary(p => p.Id, p => p.Author);

                var replies = await _commentRepository.GetQueryByPostId(postId)
                    .Where(c => c.ParentId.HasValue && parentIds.Contains(c.ParentId.Value))
                    .OrderBy(c => c.CreatedAt)
                    .Select(c => new
                    {
                        c.Id,
                        c.Content,
                        Author = c.User != null ? c.User.UserName ?? "Unknown" : "Unknown",
                        c.CreatedAt,
                        c.UserId,
                        ParentId = c.ParentId!.Value,
                        c.IsDeleted
                    })
                    .ToListAsync(ct);

                var repliesLookup = replies.ToLookup(r => r.ParentId);

                foreach (var parent in parents)
                {
                    flatResult.Add(new CommentDto(
                        Id: parent.Id,
                        Content: parent.Content,
                        Author: parent.Author,
                        CreatedAt: parent.CreatedAt,
                        UserId: parent.UserId,
                        ParentId: parent.ParentId,
                        ReplyToUserName: null,
                        IsDeleted: parent.IsDeleted
                    ));

                    foreach (var child in repliesLookup[parent.Id])
                    {
                        parentAuthorById.TryGetValue(child.ParentId, out var replyToUserName);

                        flatResult.Add(new CommentDto(
                            Id: child.Id,
                            Content: child.Content,
                            Author: child.Author,
                            CreatedAt: child.CreatedAt,
                            UserId: child.UserId,
                            ParentId: child.ParentId,
                            ReplyToUserName: replyToUserName,
                            IsDeleted: child.IsDeleted
                        ));
                    }
                }
            }

            int? newLastId = parents.LastOrDefault()?.Id;

            var response = new CommentScrollResponse<CommentDto>(
                Items: flatResult,
                LastId: newLastId,
                HasNextPage: hasNextPage,
                TotalCount: totalCount
            );

            await _cacheService.SetAsync(cacheKey, response, CacheConstants.Ttl.CommentsByPost, ct);

            return Success(response);
        }

        /// <summary>
        /// Adds a new comment to a post with the given post ID.
        /// </summary>        
        public async Task<Result<CommentCreatedDto>> AddCommentAsync
            (int postId, string content, int? parentId, CancellationToken ct = default)
        {
            var authError = ValidateAuthorized<CommentCreatedDto>();
            if (authError != null) return authError;

            var userId = WebContext!.UserId!;

            var sanitizedContent = _sanitizer.SanitizeComment(content);

            if (!string.Equals(content, sanitizedContent, StringComparison.Ordinal))
            {
                var traceContent = content.Truncate(500);
                Log.Warning(Security.XssDetectedOnCommentCreate, postId, userId, WebContext.IpAddress, traceContent);
            }

            if (string.IsNullOrWhiteSpace(sanitizedContent))
            {
                return Invalid<CommentCreatedDto>(CommentM.Errors.Empty, CommentM.Errors.EmptyCode);
            }

            var postExists = await _postRepository.IsPostActiveAsync(postId, ct);

            if (!postExists)
            {
                Log.Warning(Posts.NotFound, postId);

                return NotFound<CommentCreatedDto>(PostM.Errors.PostNotFound, PostM.Errors.PostNotFoundCode);
            }

            var comment = new Comment
            {
                Content = sanitizedContent,
                PostId = postId,
                UserId = userId,
                ParentId = parentId,
                CreatedAt = DateTime.UtcNow
            };

            await _commentRepository.AddAsync(comment, ct);
            await _commentRepository.SaveChangesAsync(ct);

            await BumpCommentsVersionAsync(postId, ct);

            var commentDto = comment.ToCreatedDto(WebContext.UserName);

            return Success(commentDto, CommentM.Success.CommentAddedSuccessfully);
        }

        /// <summary>
        /// Updates the content of an existing comment after verifying ownership.
        /// </summary>             
        public async Task<Result<CommentUpdatedDto>> UpdateCommentAsync(int commentId, string content, CancellationToken ct = default)
        {
            var authError = ValidateAuthorized<CommentUpdatedDto>();
            if (authError != null) return authError;

            var userId = WebContext!.UserId!;

            var sanitizedContent = _sanitizer.SanitizeComment(content);

            if (!string.Equals(content, sanitizedContent, StringComparison.Ordinal))
            {
                var traceContent = content.Truncate(500);
                Log.Warning(Security.XssDetectedOnCommentUpdate, commentId, userId, WebContext.IpAddress, traceContent);
            }

            if (string.IsNullOrWhiteSpace(sanitizedContent))
            {
                return Invalid<CommentUpdatedDto>(CommentM.Errors.Empty, CommentM.Errors.EmptyCode);
            }

            var existingComment = await _commentRepository.GetWithUserAsync(commentId, ct);

            if (existingComment == null)
            {
                Log.Warning(Comments.NotFound, commentId);

                return NotFound<CommentUpdatedDto>(CommentM.Errors.NotFound, CommentM.Errors.NotFoundCode);
            }

            var accessError = ValidateOwnershipOrAdmin<CommentUpdatedDto>(
                existingComment.UserId,
                CommentM.Errors.AccessDeniedCode,
                CommentM.Errors.AccessDenied
            );

            if (accessError != null)
            {
                Log.Warning(Security.AccessDenied, userId, "Update", "Comment", commentId, existingComment.UserId, WebContext.IpAddress);
                return accessError;
            }

            var isAdmin = WebContext.IsAdmin;
            var authorName = existingComment.User.UserName ?? UnknownUser;

            existingComment.Content = sanitizedContent;
            if (isAdmin && existingComment.UserId != userId)
            {
                Log.Information(Comments.AdminUpdatedComment,
                     userId,
                     commentId,
                     WebContext.UserName);
            }

            await _commentRepository.SaveChangesAsync(ct);

            await BumpCommentsVersionAsync(existingComment.PostId, ct);

            var commentDto = existingComment.ToUpdatedDto(authorName);

            return Success(commentDto, CommentM.Success.CommentUpdatedSuccessfully);
        }

        /// <summary>
        /// Deletes a comment by its ID after verifying ownership.
        /// </summary>       
        public async Task<Result<CommentDto>> DeleteCommentAsync(int commentId, CancellationToken ct = default)
        {
            var authError = ValidateAuthorized<CommentDto>();
            if (authError != null) return authError;

            var userId = WebContext!.UserId!;

            var existingComment = await _commentRepository.GetWithUserAsync(commentId, ct);

            if (existingComment == null)
            {
                Log.Warning(Comments.NotFound, commentId);

                return NotFound<CommentDto>(CommentM.Errors.NotFound, CommentM.Errors.NotFoundCode);
            }

            if (existingComment.IsDeleted)
            {
                return Success(existingComment.ToCommentDto(), CommentM.Success.CommentDeletedSuccessfully);
            }

            var accessError = ValidateOwnershipOrAdmin<CommentDto>(
                existingComment.UserId,
                CommentM.Errors.AccessDeniedCode,
                CommentM.Errors.AccessDenied
            );

            if (accessError != null)
            {
                Log.Warning(Security.AccessDenied, userId, "Delete", "Comment", commentId, existingComment.UserId, WebContext.IpAddress);
                return accessError;
            }

            var isAdmin = WebContext.IsAdmin;
            if (isAdmin && existingComment.UserId != userId)
            {
                Log.Information(Comments.AdminDeletedComment, userId, commentId, existingComment.UserId, WebContext.IpAddress);
            }

            bool hasReplies = await _commentRepository.HasRepliesAsync(commentId, ct);

            if (hasReplies)
            {
                existingComment.IsDeleted = true;
                existingComment.Content = CommentM.Messages.DeletedCommentContent;
            }
            else
            {
                await _commentRepository.DeleteAsync(existingComment, ct);                
            }

            await _commentRepository.SaveChangesAsync(ct);

            await BumpCommentsVersionAsync(existingComment.PostId, ct);

            return Success(existingComment.ToCommentDto(), CommentM.Success.CommentDeletedSuccessfully);
        }
    }
}
