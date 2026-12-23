using Application.Features.Auths.Dtos;
using Application.Services.Repositories;
using Core.Security.Hashing;
using Core.Security.JWT;
using MediatR;

namespace Application.Features.Auths.Commands.Login
{
    public class LoginCommandHandler
        : IRequestHandler<LoginCommand, LoginResponseDto>
    {
        private readonly IUserRepository _userRepo;
        private readonly ITokenHelper _tokenHelper;

        public LoginCommandHandler(
            IUserRepository userRepo,
            ITokenHelper tokenHelper)
        {
            _userRepo = userRepo;
            _tokenHelper = tokenHelper;
        }

        public async Task<LoginResponseDto> Handle(
            LoginCommand request,
            CancellationToken cancellationToken)
        {
            // Hesabın olup olmadığı ne mesajdan ne de yanıt süresinden anlaşılmalı
            var user = await _userRepo.GetByEmailAsync(request.Email);
            if (user is null)
            {
                HashingHelper.VerifyDecoy(request.Password);
                throw InvalidCredentials();
            }

            if (!HashingHelper.VerifyPasswordHash(request.Password, user.PasswordHash))
            {
                // Eski özetin denetimi çok hızlıdır; süre farkı hesabı ele vermesin
                if (HashingHelper.NeedsRehash(user.PasswordHash))
                    HashingHelper.VerifyDecoy(request.Password);
                throw InvalidCredentials();
            }

            // Eski biçimde saklanan şifre özeti ilk başarılı girişte güçlendirilir
            if (HashingHelper.NeedsRehash(user.PasswordHash))
            {
                user.PasswordHash = HashingHelper.CreatePasswordHash(request.Password);
                await _userRepo.UpdateAsync(user);
            }

            AccessToken accessToken;
            try
            {
                accessToken = _tokenHelper.CreateToken(user);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Giris tokeni olusturulamadi: {ex.Message}");
            }

            return new LoginResponseDto
            {
                Id = user.Id,
                Email = user.Email,
                FullName = $"{user.FirstName} {user.LastName}",
                PhoneNumber = user.PhoneNumber,
                Iban = user.Iban,
                ProfileImageUrl = user.ProfileImageUrl,
                Token = accessToken.Token,
                Message = "Giriş başarılı!"
            };
        }

        private static UnauthorizedAccessException InvalidCredentials() =>
            new("E-posta veya şifre hatalı.");
    }
}
