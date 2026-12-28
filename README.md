# Yordi.EntityMultiSQL

Lê classes POCO por reflexão, cria e atualiza as tabelas e faz o CRUD assíncrono. Feita para **SQLite**; também conecta em **MySQL**. Não conecta em SQL Server.

```bash
dotnet add package Yordi.EntityMultiSQL
```

**Documentação completa:** [Yordi.EntityMultiSQL/README.md](Yordi.EntityMultiSQL/README.md)

## O que há aqui

| Pasta | O que é |
|---|---|
| `Yordi.EntityMultiSQL` | A biblioteca |
| `Yordi.EntityMultiSQL.Tests` | Testes (xUnit) |
| `VisualData` | Programa de apoio para testes manuais |
| `Yordi.Tools` | Submódulo com o código da dependência, no ramo [`1.x`](https://github.com/leoyordi/Yordi.Tools/tree/1.x). Só para consulta: a compilação usa o pacote NuGet |

## Qual Yordi.Tools

Esta biblioteca depende do **Yordi.Tools 1.x** (hoje, 1.0.23), que vem junto pelo NuGet. O **Yordi.Tools 2.0 não serve**: é outra biblioteca, sem as classes de banco. O NuGet só avisa (`NU1608`) ao instalá-lo por cima, e o projeto não compila.

Licença [MIT](LICENSE).
