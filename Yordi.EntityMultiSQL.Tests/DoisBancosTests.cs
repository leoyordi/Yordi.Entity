using System.ComponentModel.DataAnnotations;
using Xunit;
using Yordi.Tools;

namespace Yordi.EntityMultiSQL.Tests
{
    [POCOtoDB(POCOType.CADASTRO)]
    public class ItemDeBanco
    {
        [Key] public int Codigo { get; set; }
        public string? Nome { get; set; }
    }

    /// <summary>
    /// Até a 1.3.2, o primeiro arquivo SQLite aberto valia para o programa inteiro:
    /// a segunda conexão lia e gravava nele, sem avisar.
    /// </summary>
    public sealed class DoisBancosTests : IDisposable
    {
        private readonly string _pasta = Directory.CreateTempSubdirectory("dois_bancos_").FullName;

        private BDConexao Nova(string arquivo) => new(new DBConfig
        {
            TipoDB = TipoDB.SQLite, Local = _pasta, Database = arquivo,
            UsarSQLiteWALMode = true, TryReconnect = 1, SecondsWaitToTry = 1
        });

        private static async Task<RepositorioResult<ItemDeBanco>> Repo(BDConexao bd)
        {
            Assert.True(await new TableCheckByType(bd, false).CriaTabela(typeof(ItemDeBanco)));
            return new RepositorioResult<ItemDeBanco>(bd);
        }

        private static async Task<string[]> Nomes(RepositorioResult<ItemDeBanco> repo)
            => (await repo.Lista()).Valor?.Select(m => m.Nome!).Order().ToArray() ?? [];

        [Fact]
        public async Task CadaConexao_GravaNoProprioArquivo()
        {
            await using var a = Nova("a.db");
            await using var b = Nova("b.db");
            var repoA = await Repo(a);
            var repoB = await Repo(b);

            await repoA.Incluir(new ItemDeBanco { Codigo = 1, Nome = "de A" });
            await repoB.Incluir(new ItemDeBanco { Codigo = 1, Nome = "de B" });

            Assert.Equal(["de A"], await Nomes(repoA));
            Assert.Equal(["de B"], await Nomes(repoB));
        }

        [Fact]
        public async Task GravacoesSimultaneas_NaoSeMisturam()
        {
            await using var a = Nova("a.db");
            await using var b = Nova("b.db");
            await Repo(a);
            await Repo(b);

            await Task.WhenAll(Enumerable.Range(1, 40).Select(i => Task.Run(async () =>
            {
                var (bd, nome) = i % 2 == 0 ? (a, "A") : (b, "B");
                var r = await new RepositorioResult<ItemDeBanco>(bd).Incluir(new ItemDeBanco { Codigo = i, Nome = nome });
                Assert.Equal(StatusOperacao.Sucesso, r.Status);
            })));

            Assert.Equal(Enumerable.Repeat("A", 20), await Nomes(new(a)));
            Assert.Equal(Enumerable.Repeat("B", 20), await Nomes(new(b)));
        }

        [Fact]
        public async Task EncerrarUma_NaoAtrapalhaAOutra()
        {
            await using var a = Nova("a.db");
            await using var b = Nova("b.db");
            var repoA = await Repo(a);
            var repoB = await Repo(b);
            await repoA.Incluir(new ItemDeBanco { Codigo = 1, Nome = "de A" });

            Assert.True(await a.LiberarLocksSQLiteAsync());
            await a.DisposeAsync();
            Assert.Equal(StatusOperacao.Sucesso, (await repoB.Incluir(new ItemDeBanco { Codigo = 2, Nome = "de B" })).Status);

            Assert.Equal(["de B"], await Nomes(repoB));
            Assert.False(File.Exists(Path.Combine(_pasta, "a.db-wal")));

            await using var conexao = await b.ObterConexaoAsync();
            await using var comando = conexao.CreateCommand();
            comando.CommandText = "PRAGMA journal_mode;";
            Assert.Equal("wal", await comando.ExecuteScalarAsync());
        }

        [Fact]
        public async Task DuasConexoesNoMesmoArquivo_VeemOsMesmosDados()
        {
            await using var x = Nova("a.db");
            await using var y = Nova("a.db");
            var repoX = await Repo(x);
            var repoY = await Repo(y);

            await repoX.Incluir(new ItemDeBanco { Codigo = 1, Nome = "de X" });
            await x.DisposeAsync();
            await repoY.Incluir(new ItemDeBanco { Codigo = 2, Nome = "de Y" });

            Assert.Equal(["de X", "de Y"], await Nomes(repoY));
        }

        public void Dispose()
        {
            // o System.Data.SQLite só solta o arquivo quando os comandos não descartados são coletados
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Directory.Delete(_pasta, true);
        }
    }
}
