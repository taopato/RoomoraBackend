using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Application.Services.Repositories;
using Core.Security;
using Domain.Entities;
using Persistence.Contexts;
using Microsoft.EntityFrameworkCore;

namespace Persistence.Repositories
{
    public class EfUserRepository : IUserRepository
    {
        private readonly AppDbContext _context;

        public EfUserRepository(AppDbContext context)
        {
            _context = context;
        }

        public async Task<List<User>> GetAllAsync()
        {
            return await _context.Users.Where(u => u.IsActive).ToListAsync();
        }

        public async Task<User?> GetByIdAsync(int id)
        {
            return await _context.Users.FirstOrDefaultAsync(x => x.Id == id && x.IsActive);
        }

        public async Task<User?> GetByEmailAsync(string email)
        {
            var normalized = EmailAddresses.TryNormalize(email);
            if (normalized is null) return null;
            var user = await _context.Users.FirstOrDefaultAsync(x => x.Email == normalized && x.IsActive);
            // Harmanlama farklı yazılışları eşit sayabilir; kayıt gerçekten bu adresin olmalı.
            return user is not null && EmailAddresses.TryNormalize(user.Email) == normalized ? user : null;
        }

        public async Task<User> AddAsync(User user)
        {
            await _context.Users.AddAsync(user);
            await _context.SaveChangesAsync();
            return user;
        }

        public async Task UpdateAsync(User user)
        {
            _context.Users.Update(user);
            await _context.SaveChangesAsync();
        }

        public async Task DeleteAsync(User user)
        {
            // Soft delete
            user.IsActive = false;
            user.DeactivatedAt = DateTime.UtcNow;
            _context.Users.Update(user);
            await _context.SaveChangesAsync();
        }

        public async Task<Dictionary<int, string>> GetAllUserDictionaryAsync()
        {
            return await _context.Users
                                 .Where(u => u.IsActive)
                                 .Select(u => new { u.Id, FullName = u.FirstName + " " + u.LastName })
                                 .ToDictionaryAsync(x => x.Id, x => x.FullName.Trim());
        }
    }
}
