using System;
using System.Collections.Generic;

namespace SmartSearch
{
    /// <summary>
    /// Portuguese -> English search vocabulary so "dividir curva" finds "Divide Curve".
    /// Keys are normalized (lowercase, no accents). Values are English words used by Grasshopper names.
    /// </summary>
    public static class Translations
    {
        private static readonly Dictionary<string, string[]> Map = Build();

        private static Dictionary<string, string[]> Build()
        {
            string[] pairs =
            {
                "dividir=divide", "divisao=divide|division", "curva=curve", "curvas=curve", "ponto=point|pt", "pontos=point|pt",
                "linha=line", "linhas=line", "polilinha=polyline", "superficie=surface|srf", "superficies=surface|srf",
                "circulo=circle", "circunferencia=circle", "arco=arc", "retangulo=rectangle", "poligono=polygon",
                "elipse=ellipse", "caixa=box", "cubo=box", "esfera=sphere", "cilindro=cylinder", "cone=cone",
                "plano=plane", "planos=plane", "vetor=vector", "vetores=vector", "numero=number", "numeros=number",
                "inteiro=integer", "texto=text|string", "painel=panel", "deslizante=slider", "controle=slider",
                "booleano=boolean", "botao=button|toggle", "alternar=toggle", "cor=colour|color", "cores=colour",
                "mover=move", "mova=move", "girar=rotate", "rotacionar=rotate", "rotacao=rotate|rotation",
                "escala=scale", "escalar=scale", "espelhar=mirror", "espelho=mirror", "orientar=orient",
                "transformar=transform", "transformacao=transform", "deslocar=offset", "deslocamento=offset",
                "extrudar=extrude", "extrusao=extrude", "unir=join|union", "juntar=join|merge|weave", "uniao=union",
                "mesclar=merge", "intersecao=intersection|intersect", "interseccao=intersection|intersect",
                "intersectar=intersect", "diferenca=difference", "subtrair=subtraction|difference|subtract",
                "somar=addition|sum", "soma=addition|sum|mass addition", "adicao=addition", "multiplicar=multiplication",
                "multiplicacao=multiplication", "dividido=division", "subtracao=subtraction", "potencia=power",
                "raiz=root|sqrt", "absoluto=absolute", "arredondar=round", "media=average", "minimo=minimum",
                "maximo=maximum", "limite=bounds|limit", "limites=bounds", "dominio=domain", "intervalo=range|domain",
                "serie=series", "sequencia=series|sequence", "aleatorio=random", "embaralhar=jitter|shuffle",
                "lista=list", "listas=list", "item=item", "itens=item", "comprimento=length", "tamanho=length|size",
                "inverter=reverse|flip", "reverter=reverse", "ordenar=sort", "classificar=sort", "dividir lista=split list",
                "deslocar lista=shift list", "repetir=repeat|duplicate", "duplicar=duplicate", "filtrar=cull|dispatch",
                "selecionar=pick|dispatch|cull", "escolher=pick|choose", "eliminar=cull|delete", "remover=cull|remove|delete",
                "apagar=delete|cull", "arvore=tree", "dados=data", "achatar=flatten", "enxertar=graft",
                "simplificar=simplify", "caminho=path", "galho=branch", "ramo=branch", "explodir=explode",
                "desconstruir=deconstruct", "construir=construct", "criar=construct|create", "area=area", "volume=volume",
                "centro=center|centroid", "centroide=centroid", "distancia=distance", "angulo=angle", "projetar=project",
                "projecao=project|projection", "malha=mesh", "malhas=mesh", "solido=brep|solid", "contorno=contour",
                "contornos=contour", "seccao=section", "secao=section", "corte=section|split|trim", "cortar=split|trim",
                "aparar=trim", "estender=extend", "prolongar=extend", "suavizar=smooth|fillet", "concordancia=fillet",
                "chanfro=chamfer", "chanfrar=chamfer", "loft=loft", "varredura=sweep", "revolucao=revolution|revolve",
                "girar perfil=revolve", "tubo=pipe", "grade=grid", "grelha=grid", "hexagonal=hexagonal",
                "populacao=populate", "popular=populate", "proximo=closest", "mais proximo=closest", "fechar=close|closed",
                "fechado=closed", "aberto=open", "inicio=start", "fim=end", "final=end", "meio=mid", "parametro=parameter",
                "avaliar=evaluate", "avaliacao=evaluate", "tangente=tangent", "normal=normal", "perpendicular=perp",
                "paralelo=parallel", "rede=network", "contornar=boundary", "borda=edge|boundary|border", "bordas=edges",
                "face=face", "faces=face", "vertices=vertices", "vertice=vertex", "triangulo=triangle",
                "triangulacao=delaunay|triangulation", "voronoi=voronoi", "atrator=attractor", "campo=field",
                "grafico=graph", "mapa=map|remap", "remapear=remap", "expressao=expression", "funcao=function",
                "condicao=condition|if", "igual=equality|equals", "maior=larger|greater", "menor=smaller|less",
                "nao=not", "verdadeiro=true", "falso=false", "agrupar=group", "grupo=group",
                "desagrupar=ungroup", "assar=bake", "visualizar=preview", "exibir=preview|display", "camada=layer",
                "referencia=reference", "importar=import", "exportar=export", "arquivo=file", "ler=read", "escrever=write",
                "tempo=timer|time", "temporizador=timer", "relogio=timer", "cluster=cluster", "script=script",
                "arredondado=round|fillet", "comprimento curva=length", "pontos de controle=control points",
                "dividir distancia=divide distance", "dividir comprimento=divide length", "quadrado=square",
                "espiral=spiral|helix", "helice=helix", "interpolar=interpolate", "interpolada=interpolate",
                "nurbs=nurbs", "torcer=twist", "dobrar=bend", "afinar=taper", "morph=morph", "caixa delimitadora=bounding box",
                "delimitadora=bounding", "envolvente=convex hull|bounding", "casco=hull", "convexo=convex",
                "medir=measure|length|area", "texto 3d=text tag|tag", "etiqueta=tag", "rotulo=tag|label",
                "pino=pin|grip", "conectar=connect|join", "relay=relay", "dividir superficie=divide surface",
                "isocurva=isocurve|iso", "subdividir=subdivide|subd", "suave=smooth", "refinar=refine",
                "largura=width", "altura=height", "profundidade=depth", "raio=radius", "diametro=diameter",
                "eixo=axis", "origem=origin"
            };

            Dictionary<string, string[]> map = new Dictionary<string, string[]>();
            foreach (string pair in pairs)
            {
                int eq = pair.IndexOf('=');
                string key = Text.Normalize(pair.Substring(0, eq));
                if (key.Contains(" "))
                {
                    // Tokens are translated one by one, so multi-word entries are redundant.
                    continue;
                }
                List<string> values = new List<string>();
                foreach (string v in pair.Substring(eq + 1).Split('|'))
                {
                    string nv = Text.Normalize(v);
                    if (nv.Length > 0 && nv != key)
                    {
                        values.Add(nv);
                    }
                }
                map[key] = values.ToArray();
            }
            return map;
        }

        /// <summary>Yields the token itself plus any English translations (exact or by prefix while typing).</summary>
        public static IEnumerable<string> Expand(string token)
        {
            yield return token;
            string[] values;
            if (Map.TryGetValue(token, out values))
            {
                foreach (string v in values)
                {
                    foreach (string part in v.Split(' '))
                    {
                        yield return part;
                    }
                }
                yield break;
            }
            if (token.Length >= 4)
            {
                // "extrud" -> extrudar -> extrude, while the user is still typing.
                HashSet<string> seen = new HashSet<string>();
                foreach (KeyValuePair<string, string[]> kv in Map)
                {
                    if (kv.Key.Length > token.Length && kv.Key.StartsWith(token, StringComparison.Ordinal))
                    {
                        foreach (string v in kv.Value)
                        {
                            foreach (string part in v.Split(' '))
                            {
                                if (seen.Add(part))
                                {
                                    yield return part;
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}
