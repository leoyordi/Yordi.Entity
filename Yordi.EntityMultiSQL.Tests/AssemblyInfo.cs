using Xunit;

// O semáforo de escrita e o pool do SQLite são do processo inteiro: um teste que encerra a
// conexão ou segura o semáforo interfere nos outros. Por isso, um de cada vez.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
