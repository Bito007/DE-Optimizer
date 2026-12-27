namespace DEOptimizer.Core
{
    /// <summary>Assistente de primeiro uso: 3 respostas + o hardware viram um nível sugerido.</summary>
    public static class Wizard
    {
        public class Question { public string Text; public (string title, string sub)[] Options; }

        public static readonly Question[] Questions =
        {
            new Question { Text = "Para que você mais usa este PC?", Options = new[] {
                ("Jogar", "O que importa é mais FPS"), ("Estudar ou trabalhar", "Navegador, textos, aulas e reuniões"), ("Um pouco de tudo", "Jogos e tarefas do dia a dia") } },
            new Question { Text = "Como o PC está no dia a dia?", Options = new[] {
                ("Trava muito", "Demora para abrir quase tudo"), ("Às vezes fica lento", "Com muita coisa aberta ou em jogos"), ("Roda bem", "Só quero deixar melhor") } },
            new Question { Text = "O que você prefere?", Options = new[] {
                ("Desempenho acima de tudo", "Aceito perder animações e a busca rápida de arquivos"), ("Equilíbrio", "Mais rápido, sem perder o que eu uso"), ("Mudar o mínimo", "Quero o Windows quase igual") } },
        };

        /// <summary>
        /// Nunca sugere "Muito baixo": esse nível desliga proteções do Windows e deve ser uma escolha consciente.
        /// </summary>
        public static Preset Suggest(int use, int feel, int prefer, Preset hardware)
        {
            int p = hardware <= Preset.Baixo ? 1 : 0;
            p += use == 0 ? 1 : use == 1 ? -1 : 0;
            p += feel == 0 ? 1 : feel == 2 ? -1 : 0;
            p += prefer == 0 ? 1 : prefer == 2 ? -2 : 0;
            return p >= 2 ? Preset.Baixo : p <= -2 ? Preset.Alto : Preset.Medio;
        }

        public static string Why(Preset p)
        {
            switch (p)
            {
                case Preset.Baixo: return "Deixa o Windows bem leve: tira animações, a indexação da busca e os aplicativos da Store em segundo plano.";
                case Preset.Alto: return "Faz só ajustes leves e seguros, como desligar anúncios e coleta de dados.";
                default: return "Acelera o PC e os jogos sem desligar os recursos que a maioria das pessoas usa.";
            }
        }

        /// <summary>Mostrar sozinho? Só para quem ainda não aplicou nenhum nível.</summary>
        public static bool ShouldShow => Reg.AppGet("WizardDone") != "1" && string.IsNullOrEmpty(Reg.AppGet("LastPreset"));
        public static void Done() => Reg.AppSet("WizardDone", "1");
    }
}
