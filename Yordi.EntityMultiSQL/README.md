# Yordi.EntityMultiSQL

Lê classes POCO por reflexão, cria e atualiza as tabelas e faz o CRUD assíncrono, sem escrever SQL.

| Banco | Situação |
|---|---|
| SQLite | É o uso principal: WAL, espera por bloqueio e encerramento limpo |
| MySQL | Conexão, tabelas e CRUD |
| SQL Server | **Não funciona**: abrir a conexão lança `NotSupportedException` |

## Instalação

```bash
dotnet add package Yordi.EntityMultiSQL
```

Requer .NET 8 ou superior. Traz junto `Yordi.Tools` 1.0.23, `System.Data.SQLite` 2.0.3, `SQLitePCLRaw` 3.0.3 e `MySql.Data` 9.7.0.

> **Não atualize o `Yordi.Tools` para a 2.0.** É outra biblioteca com o mesmo nome, sem `DBConfig`, `Chave`, `Basico`, os atributos nem `EventBaseClass`, que esta usa. O NuGet só avisa (`NU1608`), e o projeto não compila. O código certo está no ramo [`1.x`](https://github.com/leoyordi/Yordi.Tools/tree/1.x).

---

## Uso

### 1. A entidade

```csharp
using System.ComponentModel.DataAnnotations;   // [Key]
using Yordi.Tools;                             // Basico; [POCOtoDB] e [AutoIncrement] estão em System

[POCOtoDB(POCOType.CADASTRO)]
public class Produto : CommonColumns, IAuto, IDescricao
{
    [AutoIncrement] public int Auto { get; set; }
    [Key] public string Codigo { get; set; } = "";
    public string? Descricao { get; set; }
    public decimal Preco { get; set; }
    [BDIgnorar] public List<string> Fotos { get; set; } = [];
}
```

- O nome da classe é o da tabela. `[Column("nome")]` muda o da coluna.
- Com `[AutoIncrement]`, ele é a chave primária e as colunas `[Key]` formam um índice único, que impede repetição. Sem ele, no MySQL as `[Key]` são a chave primária; no SQLite continuam como índice único.
- Para localizar um registro, usa o autoincremento se for maior que zero; senão, as `[Key]`; sem nenhum dos dois, todas as colunas.
- `CommonColumns` é opcional e acrescenta data, usuário e origem da inclusão e da alteração. `Basico` já traz também `Auto` e `Descricao`.

### 2. A conexão e as tabelas

```csharp
using Yordi.EntityMultiSQL;

var config = new DBConfig
{
    TipoDB = TipoDB.SQLite,
    Local = @"C:\MeuPrograma\Database",   // a pasta precisa existir
    Database = "dados.db",                // o arquivo é criado
    UsarSQLiteWALMode = true
};
IBDConexao conexao = new BDConexao(config);

// Uma vez, ao iniciar: cria o que falta. Nenhum repositório faz isso sozinho.
var tabelas = new TableCheckByType(config.TipoDB, conexao);
tabelas.ExceptionEvent += (erro, origem, linha, arquivo) => Console.WriteLine(erro);
foreach (var tipo in conexao.Tabelas ?? [])
    await tabelas.CriaTabela(tipo);
```

`conexao.Tabelas` lista as classes com `[POCOtoDB]` dos assemblies **já carregados** ao criar a conexão. Inclui a `Temp_In_Use`, usada nas buscas com mais de 100 ids.

Se a tabela já existe, só acrescenta as colunas novas. Ficam de fora chave, autoincremento e coluna obrigatória sem `[DefaultValue]` (texto pode). Nunca apaga nem muda o tipo de uma coluna. `CriaTabela(tipo, true)` **apaga a tabela e os dados** antes de recriar.

### 3. O repositório

```csharp
var produtos = new RepositorioGenerico<Produto>(conexao);

var novo = await produtos.Incluir(new Produto { Codigo = "CP2", Descricao = "Cimento" });   // volta com Auto
var um   = await produtos.Item(new Produto { Codigo = "CP2" });     // pela chave
var dois = await produtos.Item(novo!.Auto);                         // pelo autoincremento
await produtos.AtualizarOuIncluir(new Produto { Codigo = "CP2", Descricao = "Cimento CP II" });

await produtos.Lista();                        // todos
await produtos.Lista("cim");                   // descrição contém; se for número, busca pelo Auto (exige IAuto e IDescricao)
await produtos.Lista([1, 2, 3]);               // ids
await produtos.Lista(DateTime.Today, DateTime.Today.AddDays(1));   // por DataInclusao; o fim não entra
await produtos.Lista([new Chave { Campo = "Preco", Operador = Operador.MAIORque, Valor = 10m, Tipo = Tipo.MONEY }]);
```

`Lista(p => p.Preco > 10)` também existe, mas **traz a tabela inteira para a memória** e filtra depois. Para filtrar no banco, use `Chave`.

Para consultas próprias, herde de `RepositorioGenerico<T>` e use `ListaByTSQL` e `ExecuteSQL`.

---

## Erros: `Result<T>`

Os métodos acima **não lançam exceção de banco**. Devolvem `null`, `false` ou `0` e avisam por `ExceptionEvent`, `ErroEvent` e `Mensagem`. Assim não dá para separar "não existe" de "deu erro".

`RepositorioResult<T>` e `RepositorioGenericoResult<T>` têm os mesmos métodos, com resposta explícita:

```csharp
var produtos = new RepositorioGenericoResult<Produto>(conexao);

var r = await produtos.Item(new Produto { Codigo = "CP2" });
switch (r.Status)
{
    case StatusOperacao.Sucesso:       Usar(r.Valor!);       break;
    case StatusOperacao.NaoEncontrado: Avisar("não existe"); break;
    case StatusOperacao.Bloqueado:     AgendarRetry();       break;
    default:                           Logar(r.Erro);        break;
}
```

| Status | Quando |
|---|---|
| `Sucesso` | Achou, incluiu ou alterou |
| `NaoEncontrado` | Executou, mas sem registro |
| `Conflito` | Em `AtualizarOuIncluir`, a condição casou com mais de um registro; a quantidade vem em `LinhasAfetadas` |
| `Bloqueado` | Banco ocupado; vale tentar de novo |
| `Erro` | Exceção do banco ou do mapeamento, inclusive **chave repetida**. `r.Erro.Data` traz o SQL e os parâmetros |

Use uma instância por operação: a captura do erro usa os eventos dela, e duas operações ao mesmo tempo se misturam.

Para gravar filhos junto com o pai, sobrescreva o método que devolve `Result<T>`:

```csharp
public class PedidoRepo(IBDConexao bd) : RepositorioResult<Pedido>(bd)
{
    private readonly RepositorioResult<ItemPedido> _itens = new(bd);

    public override async Task<Result<Pedido>> Atualizar(Pedido p)
    {
        var r = await base.Atualizar(p);
        if (r.Sucesso)
            foreach (var item in p.Itens)
                await _itens.Atualizar(item);   // cada gravação é uma transação própria
        return r;
    }
}
```

Quem chama por uma variável do tipo `RepositorioAsyncAbstract<T>` cai nos métodos sem `Result`, e a sobrescrita não é usada.

---

## Índices

```csharp
public class Produto : Basico, IPOCOIndexes
{
    public IEnumerable<IPOCOIndexes.IndexInfo> GetIndexes() =>
    [
        new() { IndexName = "IX_Produto_Descricao", Columns = ["Descricao"], IsUnique = false }
    ];
}
```

- Criados e conferidos em `CriaTabela`. Se as colunas mudarem, o índice é refeito.
- Só mexe nos que começam com `IX_NomeDaTabela_`: use sempre esse prefixo. Os desse prefixo que saírem de `GetIndexes` são apagados, menos quando a lista fica vazia.
- Mudar só `IsUnique` ou a condição não refaz o índice: troque o nome.
- **Índice parcial** (`Chaves`) só funciona no SQLite e só com valor nulo, que vira `WHERE [Campo] IS NULL`. Com outro valor, o SQLite recusa, os índices seguintes não são criados e `CriaTabela` devolve `true` mesmo assim. O erro só aparece em `ExceptionEvent`.

---

## SQLite: pausar e encerrar

```csharp
await conexao.CheckpointSQLiteAsync();      // pausa: leva o WAL para o arquivo principal e continua em WAL

await conexao.LiberarLocksSQLiteAsync();    // fim do programa: também remove os arquivos -wal e -shm
await conexao.DisposeAsync();
```

As gravações do programa passam uma por vez, com espera de até 30 segundos. Cada operação abre a própria conexão.

Para usar mais de um banco, crie um `BDConexao` para cada arquivo. Eles não se misturam, mas a fila de gravação é uma só para o programa.

> **Vem da 1.3.2 ou anterior e usa dois arquivos SQLite no mesmo programa?** Até ali, tudo ia para o primeiro arquivo aberto. Ao atualizar, o segundo passa a ser usado e começa vazio: os dados dele estão no primeiro.

---

## Limitações conhecidas

Conferidas na 1.3.3:

- **Lista sem resultado é `null`**, não uma lista vazia. Com `Result`, vem `NaoEncontrado`.
- **Atualizar exige ao menos uma coluna além da chave.** Sem ela, o SQL sai inválido e dá erro.
- **Texto nulo é gravado como vazio.** Por isso um índice único em coluna de texto opcional aceita só um registro sem valor.
- **`DataInclusao` e `DataAlteracao`** ficam em UTC no SQLite e são convertidas para a hora local na leitura.
- **`Upsert`** de um registro existente devolve o objeto sem o `Auto`. `AtualizarOuIncluir` devolve com ele.
- **`TipoAutorInclusao`** é gravado, mas não vem preenchido no objeto que `Incluir` devolve; vem ao ler de novo.

---

## Evolução (resumo)

- **1.3.3**
  - **Fix:** dois ou mais bancos SQLite no mesmo programa: cada `BDConexao` usa o arquivo do seu `DBConfig`. Antes, todas liam e gravavam no primeiro arquivo aberto
  - **Atenção:** quem já usava dois arquivos tem os dados do segundo dentro do primeiro
  - dependência: `Yordi.Tools` limitado à 1.x (1.0.23 ou superior, abaixo de 2.0)
- **1.3.2**
  - **Novo:** propagação de `ControleAlteracao.TipoAutor` nos mesmos fluxos em que o ORM já propagava `ControleAlteracao.Usuario`
  - **Novo:** `Insert`/`Update` por coluna agora preenchem `TipoAutorInclusao` e `TipoAutorAlteracao` quando presentes no POCO
  - **Novo:** caminhos que materializam `ICommonColumns` em memória agora copiam `TipoAutorInclusao`/`TipoAutorAlteracao` de forma simétrica a `Usuario`
  - dependência: `Yordi.Tools` 1.0.23
- **1.3.1**
  - **Atualização:** dependência `Yordi.Tools` para `1.0.23` (com `ControleAlteracao` por cadeia de chamada via `AsyncLocal`)
  - **Compatibilidade:** sem mudança de API pública no ORM; adoção do novo comportamento de autoria ocorre via pacote `Yordi.Tools`
- **1.3.0**
  - **Novo:** resultado encapsulado `Result<T>` + `StatusOperacao` (`Sucesso`, `NaoEncontrado`, `Conflito`, `Bloqueado`, `Erro`) — elimina a ambiguidade de `null`/`false`/`0` e a corrida do campo `Mensagem` compartilhado
  - **Novo:** `RepositorioResult<T>` — classe-base que herda de `RepositorioAsyncAbstract` e oculta (via `new`) os métodos públicos, retornando sempre `Result<T>`; o SQL permanece único na base
  - **Novo:** `RepositorioGenericoResult<T>` — equivalente encapsulado de `RepositorioGenerico<T>` (atalhos `Lista(string)`/`PorAutoMinMax` retornando `Result<T>`)
  - **Novo:** `ConflitoException` (`AtualizarOuIncluir` com `WHERE` ambíguo) e `BloqueioException` (timeout de lock), classificadas como `Conflito`/`Bloqueado`; `database is locked` do SQLite também é reconhecido como `Bloqueado`, permitindo retry
  - **Novo:** projeto de testes xUnit `Yordi.EntityMultiSQL.Tests` (cobre `Conflito`, `Bloqueado`, `Erro`, `Sucesso` e `NaoEncontrado`)
  - **Mudança de comportamento:** timeout de lock agora dispara `ExceptionEvent` (antes `MessageEvent`); a API existente permanece compatível
  - dependência: `Yordi.Tools` 1.0.22
- **1.2.5**
  - **Fix:** `AtualizaValor` lançava `InvalidCastException` ao processar propriedades `DateOnly` mapeadas como `Tipo.DATA` — o cast direto `(DateTime)c.Valor` foi substituído por um guard `is DateOnly`, deixando o valor passar sem modificação para normalização em `CriaParameter`
  - **Fix:** `Objeto(DataRow)` — `TimeOnly` e `TimeSpan` agora reconhecem o formato `"0001-01-01 HH:mm:ss.fff"` gravado pelo `CriaParameter`, usando `DateTime.TryParse` como fallback; formatos tradicionais (`"HH:mm"`, `"HH:mm:ss"`, `"d.HH:mm:ss.fff"`) continuam suportados
- **1.2.4**
  - **Fix:** `CriaParameter` passa a usar `DbType.String` para `Tipo.HORA` — elimina truncamento de segundos e milissegundos causado por `DbType.Time` no `System.Data.SQLite`
  - **Novo:** `TimeSpan` e `TimeOnly` são serializados como `"0001-01-01 HH:mm:ss.fff"`, formato DATETIME-like compatível com as funções nativas do SQLite (`time()`, `strftime()`, comparações e ordenação)
  - **Novo:** `DateOnly` é serializado como `"yyyy-MM-dd"` com `DbType.String` explícito, evitando conflito com `DbType.DateTime` que seria atribuído pelo mapeamento `Tipo.DATA` após atualização do `Yordi.Tools`
  - **Compatibilidade:** o formato ISO 8601 TEXT é lexicograficamente ordenável — `ORDER BY` em colunas de data/hora funciona corretamente; sem quebra para tabelas já existentes gravadas pelo driver
- **1.2.3**
  - **Fix:** verificação de existência da coluna no `DataRow` antes de acessar — evita `ArgumentException` silenciado para propriedades sem coluna correspondente
  - **Fix:** tipo valor não-anulável (`int`, `bool`, etc.) com valor nulo no banco mantém o `default` do tipo em vez de lançar `ArgumentException`
  - **Fix:** conversão UTC→Local para campos de auditoria (`DataInclusao`/`DataAlteracao`) reativada e corrigida — respeita `DateTime.Kind` para evitar dupla conversão quando o driver já retorna `Local` (comportamento padrão do `System.Data.SQLite`)
  - **Fix:** `long→int` com `checked` cast para detectar overflow; `bool` tratado via comparação com `0`/`1` (padrão SQLite)
  - **Fix:** condição invertida em `Datas()` que impedia lançar `ArgumentException` quando `T` não herdava de `CommonColumns`
  - **Novo:** suporte a `DateOnly`, `TimeOnly`, `TimeSpan` e `DateTimeOffset` no mapeamento — converte a partir de `string`, `DateTime`, `TimeSpan` e valores numéricos Unix timestamp (`long`/`int`) para total compatibilidade com SQLite
  - **Novo:** cache estático de `PropertyInfo[]` por tipo (`ConcurrentDictionary`) — evita reflexão repetida em grandes volumes de dados
- **1.2.2**
  - atualização e verificação de dependências: MySql.Data 9.7.0, SQLitePCLRaw 3.0.3, System.Data.SQLite 2.0.3, Yordi.Tools 1.0.19
- **1.2.1**
  - adicionado `CheckpointSQLiteAsync` para checkpoint manual sem alterar `journal_mode`
  - documentação de uso para ciclos `OnPause`/`OnContinue`/`OnStop` em serviços
- **1.2.0**
  - consolidação dos recursos de concorrência SQLite
  - melhorias para cenários de `database is locked`
  - gerenciamento de WAL e locks no ciclo de vida da conexão
- **1.1.4**
  - ajustes de dependência (`Chave` em `Yordi.Tools`)
- **1.1.3**
  - **DEPRECATED** (não utilizar)

---

## Licença

MIT. Autor: Leopoldo Yordi ([@leoyordi](https://github.com/leoyordi)).
