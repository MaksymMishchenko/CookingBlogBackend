using PostApiService.Models.Dto.Response;

namespace PostApiService.Repositories
{
    public interface IPostRepository : IRepository<Post>
    {
        IQueryable<Post> GetPublicFilteredPosts(string? search, bool? onlyActive, string? categorySlug);

        IQueryable<Post> GetAdminFilteredAndSortedPosts(string? search, bool? onlyActive, int? categoryId, string? sortBy, string? sortDirection, string? authorId);

        Task<bool> IsPostActiveAsync(int postId, CancellationToken ct);

        Task<Post?> GetByIdWithAuthorsAsync(int id, CancellationToken ct = default);

        Task<PostDetailsDto?> GetPostDetailsBySlugAsync(
            string slug,
            string categorySlug,
            bool onlyActive = true,
            CancellationToken ct = default);
    }
}
