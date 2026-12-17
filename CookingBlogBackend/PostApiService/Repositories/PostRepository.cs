using PostApiService.Helper;
using PostApiService.Models.Dto.Response;

namespace PostApiService.Repositories
{
    public class PostRepository : Repository<Post>, IPostRepository
    {
        public PostRepository(ApplicationDbContext context) : base(context) { }

        private IQueryable<Post> ApplyCommonFilters(string? search, bool? onlyActive)
        {
            var query = _dbSet.AsNoTracking().Include(p => p.Category).AsQueryable();

            if (onlyActive.HasValue)
                query = query.Where(p => p.IsActive == onlyActive.Value);

            if (!string.IsNullOrWhiteSpace(search))
            {
                var q = search.Trim().ToLower();
                query = query.Where(p =>
                    p.Title.ToLower().Contains(q) ||
                    p.Description.ToLower().Contains(q) ||
                    p.Content.ToLower().Contains(q));
            }

            return query;
        }

        public IQueryable<Post> GetPublicFilteredPosts(string? search, bool? onlyActive, string? categorySlug)
        {
            var query = ApplyCommonFilters(search, onlyActive);

            if (!string.IsNullOrWhiteSpace(categorySlug))
                query = query.Where(p => p.Category.Slug == categorySlug);

            return query.OrderByDescending(p => p.CreatedAt);
        }

        public IQueryable<Post> GetAdminFilteredAndSortedPosts
            (string? search, bool? onlyActive, int? categoryId, string? sortBy, string? sortDirection, string? authorId)
        {
            var query = ApplyCommonFilters(search, onlyActive);

            if (categoryId.HasValue)
                query = query.Where(p => p.CategoryId == categoryId.Value);

            if (!string.IsNullOrWhiteSpace(authorId))
                query = query.Where(p => p.AuthorId == authorId);

            query = (sortBy, sortDirection?.ToLower()) switch
            {
                ("title", "asc") => query.OrderBy(p => p.Title),
                ("title", "desc") => query.OrderByDescending(p => p.Title),
                ("createdAt", "asc") => query.OrderBy(p => p.CreatedAt),
                ("createdAt", "desc") => query.OrderByDescending(p => p.CreatedAt),
                _ => query.OrderByDescending(p => p.CreatedAt)
            };

            return query;
        }

        public async Task<bool> IsPostActiveAsync(int postId, CancellationToken ct)
        {
            return await _dbSet.AnyAsync(p => p.Id == postId && p.IsActive, ct);
        }

        public async Task<Post?> GetByIdWithAuthorsAsync(int id, CancellationToken ct = default)
        {
            return await _dbSet
                .Include(p => p.Author)
                .FirstOrDefaultAsync(p => p.Id == id, ct);
        }

        public async Task<PostDetailsDto?> GetPostDetailsBySlugAsync(
            string slug,
            string categorySlug,
            bool onlyActive = true,
            CancellationToken ct = default)
        {
            var query = _dbSet.AsNoTracking();

            if (onlyActive)
            {
                query = query.Where(p => p.IsActive);
            }

            return await query
                .Where(p => p.Slug == slug && p.Category.Slug == categorySlug)
                .ToDetailsDtoExpression()
                .FirstOrDefaultAsync(ct);
        }

        public override async Task<Post?> GetByIdAsync(int id, CancellationToken ct = default)
        {
            return await _dbSet
                .Include(p => p.Category)
                .FirstOrDefaultAsync(p => p.Id == id, ct);
        }
    }
}