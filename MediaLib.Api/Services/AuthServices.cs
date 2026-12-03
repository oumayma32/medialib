using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using MediaLib.Api.Data;
using MediaLib.Api.Models;
using MediaLib.Shared;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace MediaLib.Api.Services;

public class JwtOptions
{
    public string Issuer { get; set; } = "";
    public string Audience { get; set; } = "";
    public string Key { get; set; } = "";
    public int AccessTokenMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 7;
}

public interface ITokenService
{
    (string Token, DateTime ExpireLe) CreerAccessToken(Utilisateur u, IEnumerable<string> roles);
    (string Brut, string Hash) CreerRefreshToken();
    string Hasher(string valeur);
}

public class TokenService(IOptions<JwtOptions> options, TimeProvider time) : ITokenService
{
    readonly JwtOptions _o = options.Value;

    public (string Token, DateTime ExpireLe) CreerAccessToken(Utilisateur u, IEnumerable<string> roles)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var expire = now.AddMinutes(_o.AccessTokenMinutes);

        var claims = new List<Claim>
        {
            new("sub", u.Id), new("email", u.Email ?? ""),
            new("name", $"{u.Prenom} {u.Nom}".Trim()), new("jti", Guid.NewGuid().ToString()),
        };
        if (!string.IsNullOrEmpty(u.AvatarRef)) claims.Add(new Claim("avatar", u.AvatarRef));
        claims.AddRange(roles.Select(r => new Claim("role", r)));

        var descripteur = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = _o.Issuer, Audience = _o.Audience, NotBefore = now, Expires = expire,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_o.Key)), SecurityAlgorithms.HmacSha256),
        };
        return (new JsonWebTokenHandler().CreateToken(descripteur), expire);
    }

    public (string Brut, string Hash) CreerRefreshToken()
    {
        var brut = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        return (brut, Hasher(brut));
    }

    public string Hasher(string valeur) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(valeur)));
}

public interface IAuthService
{
    Task<Resultat<ProfilDto>> InscriptionAsync(InscriptionDto dto);
    Task<Resultat<AuthResponse>> ConnexionAsync(ConnexionDto dto);
    Task<Resultat<AuthResponse>> RefreshAsync(string refreshToken);
    Task<Resultat<bool>> DeconnexionAsync(string refreshToken);
    Task<Resultat<ProfilDto>> ProfilAsync(string userId);
    Task<Resultat<ProfilDto>> ModifierProfilAsync(string userId, ProfilEditDto dto);
}

public class AuthService(UserManager<Utilisateur> um, AppDbContext db, ITokenService tokens,
    IOptions<JwtOptions> options, TimeProvider time, MediaLib.Api.Notifications.INotificationService notifications) : IAuthService
{
    public async Task<Resultat<ProfilDto>> InscriptionAsync(InscriptionDto dto)
    {
        if (!await ValidationImages.ValiderAsync(db, dto.AvatarRef, avatars: true, externe: false, images: false))
            return Resultat<ProfilDto>.Echec(ErreurType.Invalide, "Avatar invalide.");

        string? telephone = null;
        if (!string.IsNullOrWhiteSpace(dto.Telephone))
        {
            if (!Telephone.TryNormaliser(dto.Telephone, out var e164, out var erreurTel))
                return Resultat<ProfilDto>.Echec(ErreurType.Invalide, erreurTel!);
            telephone = e164;
        }
        if (dto.WhatsAppActif && telephone is null)
            return Resultat<ProfilDto>.Echec(ErreurType.Invalide, "Saisissez un numéro pour activer WhatsApp.");

        var user = new Utilisateur
        {
            Telephone = telephone, WhatsAppActif = dto.WhatsAppActif && telephone is not null,
            AvatarRef = string.IsNullOrWhiteSpace(dto.AvatarRef) ? AvatarParDefaut(dto.Email) : dto.AvatarRef,
            UserName = dto.Email.Trim(), Email = dto.Email.Trim(),
            Nom = dto.Nom.Trim(), Prenom = dto.Prenom.Trim(),
            DateInscription = time.GetUtcNow().UtcDateTime,
        };
        var res = await um.CreateAsync(user, dto.MotDePasse);
        if (!res.Succeeded)
            return Resultat<ProfilDto>.Echec(ErreurType.Invalide, string.Join(" ", res.Errors.Select(e => e.Description)));

        await um.AddToRoleAsync(user, Roles.Membre);
        if (user.WhatsAppActif) await notifications.ConfirmerActivationAsync(user.Id);
        return Resultat<ProfilDto>.Ok(await VersProfilAsync(user));
    }

    public async Task<Resultat<AuthResponse>> ConnexionAsync(ConnexionDto dto)
    {
        const string generique = "Identifiants invalides.";
        var user = await um.FindByEmailAsync(dto.Email.Trim());
        if (user is null) return Resultat<AuthResponse>.Echec(ErreurType.NonAuthentifie, generique);
        if (await um.IsLockedOutAsync(user))
            return Resultat<AuthResponse>.Echec(ErreurType.Interdit, "Compte verrouillé ou désactivé.");

        if (!await um.CheckPasswordAsync(user, dto.MotDePasse))
        {
            await um.AccessFailedAsync(user);
            if (await um.IsLockedOutAsync(user))
                await notifications.AlerteSecuriteAsync(user.Id, $"Compte verrouillé après plusieurs échecs de connexion : {user.Email}");
            return Resultat<AuthResponse>.Echec(ErreurType.NonAuthentifie, generique);
        }
        await um.ResetAccessFailedCountAsync(user);
        return Resultat<AuthResponse>.Ok(await EmettreAsync(user));
    }

    public async Task<Resultat<AuthResponse>> RefreshAsync(string refreshToken)
    {
        var hash = tokens.Hasher(refreshToken);
        var rt = await db.RefreshTokens.FirstOrDefaultAsync(r => r.TokenHash == hash);
        var now = time.GetUtcNow().UtcDateTime;
        if (rt is null) return Resultat<AuthResponse>.Echec(ErreurType.NonAuthentifie, "Refresh token invalide.");

        if (rt.RevoqueLe is not null)
        {
            await db.RefreshTokens.Where(r => r.UtilisateurId == rt.UtilisateurId && r.RevoqueLe == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.RevoqueLe, now));
            return Resultat<AuthResponse>.Echec(ErreurType.NonAuthentifie, "Refresh token déjà utilisé : sessions révoquées.");
        }
        if (rt.ExpireLe <= now) return Resultat<AuthResponse>.Echec(ErreurType.NonAuthentifie, "Refresh token expiré.");

        var user = await um.FindByIdAsync(rt.UtilisateurId);
        if (user is null || await um.IsLockedOutAsync(user))
            return Resultat<AuthResponse>.Echec(ErreurType.NonAuthentifie, "Compte indisponible.");

        rt.RevoqueLe = now;
        return Resultat<AuthResponse>.Ok(await EmettreAsync(user));
    }

    public async Task<Resultat<bool>> DeconnexionAsync(string refreshToken)
    {
        var hash = tokens.Hasher(refreshToken);
        var rt = await db.RefreshTokens.FirstOrDefaultAsync(r => r.TokenHash == hash);
        if (rt is not null && rt.RevoqueLe is null)
        {
            rt.RevoqueLe = time.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync();
        }
        return Resultat<bool>.Ok(true);
    }

    public async Task<Resultat<ProfilDto>> ProfilAsync(string userId)
    {
        var user = await um.FindByIdAsync(userId);
        return user is null
            ? Resultat<ProfilDto>.Echec(ErreurType.Introuvable, "Utilisateur introuvable.")
            : Resultat<ProfilDto>.Ok(await VersProfilAsync(user));
    }

    public async Task<Resultat<ProfilDto>> ModifierProfilAsync(string userId, ProfilEditDto dto)
    {
        var user = await um.FindByIdAsync(userId);
        if (user is null) return Resultat<ProfilDto>.Echec(ErreurType.Introuvable, "Utilisateur introuvable.");
        if (!await ValidationImages.ValiderAsync(db, dto.AvatarRef, avatars: true, externe: false, proprietaire: userId))
            return Resultat<ProfilDto>.Echec(ErreurType.Invalide, "Avatar invalide.");
        string? tel = null;
        if (!string.IsNullOrWhiteSpace(dto.Telephone))
        {
            if (!Telephone.TryNormaliser(dto.Telephone, out var e164, out var erreurTel))
                return Resultat<ProfilDto>.Echec(ErreurType.Invalide, erreurTel!);
            tel = e164;
        }
        if (dto.WhatsAppActif && tel is null)
            return Resultat<ProfilDto>.Echec(ErreurType.Invalide, "Saisissez un numéro pour activer WhatsApp.");

        var etaitActif = user.WhatsAppActif;
        var ancienTel = user.Telephone;
        user.Telephone = tel;
        user.WhatsAppActif = dto.WhatsAppActif && tel is not null;
        user.Nom = dto.Nom.Trim(); user.Prenom = dto.Prenom.Trim();
        user.AvatarRef = string.IsNullOrWhiteSpace(dto.AvatarRef) ? AvatarParDefaut(user.Email ?? user.Id) : dto.AvatarRef;
        var res = await um.UpdateAsync(user);
        if (res.Succeeded && user.WhatsAppActif && (!etaitActif || ancienTel != user.Telephone))
            await notifications.ConfirmerActivationAsync(user.Id);
        return res.Succeeded
            ? Resultat<ProfilDto>.Ok(await VersProfilAsync(user))
            : Resultat<ProfilDto>.Echec(ErreurType.Invalide, string.Join(" ", res.Errors.Select(e => e.Description)));
    }

    static string AvatarParDefaut(string email) => "avatar:" + email.Sum(c => c) % ImageRefs.NombreAvatars;

    async Task<ProfilDto> VersProfilAsync(Utilisateur u) =>
        new(u.Id, u.Email ?? "", u.Nom, u.Prenom, u.DateInscription, (await um.GetRolesAsync(u)).ToList(), u.AvatarRef, u.Telephone, u.WhatsAppActif);

    async Task<AuthResponse> EmettreAsync(Utilisateur user)
    {
        var roles = await um.GetRolesAsync(user);
        var (access, expire) = tokens.CreerAccessToken(user, roles);
        var (brut, hash) = tokens.CreerRefreshToken();
        var now = time.GetUtcNow().UtcDateTime;
        db.RefreshTokens.Add(new RefreshToken
        {
            TokenHash = hash, UtilisateurId = user.Id, CreeLe = now, ExpireLe = now.AddDays(options.Value.RefreshTokenDays),
        });
        await db.SaveChangesAsync();
        return new AuthResponse(access, brut, new DateTimeOffset(expire, TimeSpan.Zero));
    }
}

public interface IAdminService
{
    Task<IReadOnlyList<UtilisateurAdminDto>> ListerAsync();
    Task<Resultat<bool>> ChangerRoleAsync(string adminId, string id, string role);
    Task<Resultat<bool>> ChangerStatutAsync(string adminId, string id, bool actif);
}

public class AdminService(UserManager<Utilisateur> um, AppDbContext db, TimeProvider time) : IAdminService
{
    public async Task<IReadOnlyList<UtilisateurAdminDto>> ListerAsync()
    {
        var users = await um.Users.AsNoTracking().OrderBy(u => u.Email).ToListAsync();
        var roles = await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id
                           select new { ur.UserId, r.Name }).ToListAsync();
        var maintenant = time.GetUtcNow();
        return users.Select(u => new UtilisateurAdminDto(
            u.Id, u.Email ?? "", u.Nom, u.Prenom,
            roles.Where(r => r.UserId == u.Id).Select(r => r.Name!).ToList(),
            !(u.LockoutEnd is { } fin && fin > maintenant), u.AvatarRef)).ToList();
    }

    public async Task<Resultat<bool>> ChangerRoleAsync(string adminId, string id, string role)
    {
        if (!Roles.Tous.Contains(role)) return Resultat<bool>.Echec(ErreurType.Invalide, "Rôle inconnu.");
        if (id == adminId) return Resultat<bool>.Echec(ErreurType.Conflit, "Vous ne pouvez pas modifier votre propre rôle.");
        var user = await um.FindByIdAsync(id);
        if (user is null) return Resultat<bool>.Echec(ErreurType.Introuvable, "Utilisateur introuvable.");

        var actuels = await um.GetRolesAsync(user);
        await um.RemoveFromRolesAsync(user, actuels);
        await um.AddToRoleAsync(user, role);
        return Resultat<bool>.Ok(true);
    }

    public async Task<Resultat<bool>> ChangerStatutAsync(string adminId, string id, bool actif)
    {
        if (id == adminId && !actif) return Resultat<bool>.Echec(ErreurType.Conflit, "Vous ne pouvez pas désactiver votre propre compte.");
        var user = await um.FindByIdAsync(id);
        if (user is null) return Resultat<bool>.Echec(ErreurType.Introuvable, "Utilisateur introuvable.");

        await um.SetLockoutEnabledAsync(user, true);
        if (actif)
        {
            await um.SetLockoutEndDateAsync(user, null);
            await um.ResetAccessFailedCountAsync(user);
        }
        else
        {
            await um.SetLockoutEndDateAsync(user, DateTimeOffset.MaxValue);
            var now = time.GetUtcNow().UtcDateTime;
            await db.RefreshTokens.Where(r => r.UtilisateurId == id && r.RevoqueLe == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.RevoqueLe, now));
        }
        return Resultat<bool>.Ok(true);
    }
}
