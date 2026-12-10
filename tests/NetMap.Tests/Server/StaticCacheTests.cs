using NetMap.Server.Services;

namespace NetMap.Tests.Server;

/// <summary>Cache do frontend: a página principal sempre confere versão nova; arquivos com hash no nome ficam guardados.</summary>
public class StaticCacheTests
{
    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/cadastro/equipamentos")]
    public void Pagina_principal_sempre_confere_versao_nova(string path) =>
        Assert.Equal("no-cache", StaticCache.CacheControlFor(path));

    [Fact]
    public void Assets_com_hash_ficam_guardados_um_ano() =>
        Assert.Equal("public, max-age=31536000, immutable", StaticCache.CacheControlFor("/assets/index-dnpw-R-C.js"));

    [Theory]
    [InlineData("/favicon.svg")]
    [InlineData("/geo/brasil.json")]
    public void Outros_arquivos_conferem_a_cada_hora(string path) =>
        Assert.Equal("public, max-age=3600", StaticCache.CacheControlFor(path));
}
