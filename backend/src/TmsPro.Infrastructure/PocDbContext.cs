using Microsoft.EntityFrameworkCore;

namespace TmsPro.Infrastructure;

public sealed class PocDbContext(DbContextOptions<PocDbContext> options) : DbContext(options);
