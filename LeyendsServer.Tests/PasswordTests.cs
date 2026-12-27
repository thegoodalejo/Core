namespace LeyendsServer.Tests;

public class PasswordTests
{
    private readonly PasswordHasher hasher = new(iterations: 10);
    private readonly InMemoryUserStore store = new();
    private Authenticator Auth => new(store, hasher);

    [Fact]
    public void El_hash_verifica_solo_la_contrasena_correcta()
    {
        string hash = hasher.Hash("Contraseña-ñ");

        Assert.True(PasswordHasher.Verify("Contraseña-ñ", hash));
        Assert.False(PasswordHasher.Verify("Contrase?a-?", hash));
        Assert.DoesNotContain("Contrase", hash);
        Assert.NotEqual(hash, hasher.Hash("Contraseña-ñ")); // sal distinta cada vez
    }

    [Fact]
    public void Un_hash_antiguo_vale_aunque_cambien_las_iteraciones()
    {
        string old = new PasswordHasher(iterations: 3).Hash("a");

        Assert.True(PasswordHasher.Verify("a", old));
    }

    [Theory]
    [InlineData("")]
    [InlineData("texto")]
    [InlineData("pbkdf2-sha256$0$AAAA$AAAA")]
    [InlineData("pbkdf2-sha256$1$###$AAAA")]
    [InlineData("pbkdf2-sha256$1$AAAA$")]
    [InlineData("md5$1$AAAA$AAAA")]
    public void Un_hash_estropeado_no_deja_entrar(string stored) =>
        Assert.False(PasswordHasher.Verify("", stored));

    [Fact]
    public async Task Migra_a_hash_en_el_primer_login_correcto_y_sigue_entrando()
    {
        var user = store.Add("ana", plainPassword: "clave");

        Assert.NotNull(await Auth.Authenticate("ana", "clave"));

        Assert.Null(user.user_pass);
        Assert.StartsWith("pbkdf2-sha256$", user.user_pass_hash);
        Assert.NotNull(await Auth.Authenticate("ana", "clave"));
        Assert.Null(await Auth.Authenticate("ana", "otra"));
        Assert.Null(await Auth.Authenticate("ana", user.user_pass_hash!)); // el hash no sirve como contraseña
    }

    [Fact]
    public async Task Un_login_fallido_no_migra_nada()
    {
        var user = store.Add("ana", plainPassword: "clave");

        Assert.Null(await Auth.Authenticate("ana", "mal"));

        Assert.Equal("clave", user.user_pass);
        Assert.Null(user.user_pass_hash);
    }

    [Fact]
    public async Task Rechaza_usuario_inexistente_cuenta_sin_contrasena_y_cuenta_deshabilitada()
    {
        store.Add("vacia", plainPassword: "");
        store.Add("nula");
        store.Add("baja", plainPassword: "clave", available: false);

        Assert.Null(await Auth.Authenticate("nadie", ""));
        Assert.Null(await Auth.Authenticate("vacia", ""));
        Assert.Null(await Auth.Authenticate("nula", ""));
        Assert.Null(await Auth.Authenticate("baja", "clave"));
    }
}
