using System;
using System.Linq;
using System.Collections.Generic;

namespace RimRacing.Core;

// FRA academy names. Weights describe a fictional grid, not passports or driver ability.
// Fixed ordering, ordinal comparisons and a private stream keep the selection replayable.
internal static class DriverNames {
    sealed record Pool(int Weight,string[] First,string[] Last);
    static Pool Group(int weight,string first,string last)=>new(weight,first.Split(' '),last.Split(' '));
    static readonly Pool[] pools={
        Group(20,"Owen Jack Evan Theo Arthur Alex Jude Finn Leah Erin Alice Ruby Holly Grace Isla Hazel",
            "Bennett Wilson Harper Grant Cooper Clarke Foster Morgan Shaw Fraser Collins Parker Walker Brooks Hayes Ellis"),
        Group(13,"Liam Elliot Caleb Miles Felix Blake Ethan Rowan Ava Chloe Riley Avery Brooke April Morgan Claire",
            "Taylor Campbell Reid Turner Flynn Riley Dawson Webb O'Brien Bell Baker Sutton Hart Kennedy Palmer Lane"),
        Group(12,"Jules Louis Hugo Luc Adrien Maxime Étienne Rémi Camille Léa Inès Manon Elise Margot Noémie Louise",
            "Laurent Girard Garnier Blanc Roux Duval Morel Mercier Vidal Faure Perrin Dubois Lefèvre Renard Renaud Bernard"),
        Group(10,"Lukas Jan Timo Leon Lars Emil Florian Bram Lina Marit Hanna Nina Anika Julia Lena Lotte",
            "Weber Keller Fischer Bauer Hoffmann Vogel Huber Meyer Janssen Visser Smit Bakker Bos Vos Kramer Winter"),
        Group(9,"Luca Marco Paolo Elio Enzo Matteo Dario Giorgio Sofia Giulia Chiara Bianca Elena Viola Marta Gaia",
            "Conti Riva Romano Ferri Costa Gallo Serra Greco Mancini Ricci Marino DeLuca Fontana Moretti Russo Lombardi"),
        Group(13,"Diego Carlos Javier Pablo Andrés Mateo Joaquín Rafael Lucía Valentina María Alba Carmen Paula Clara Abril",
            "Vega Torres Medina Campos Reyes Cruz Morales Rojas Romero Navarro Díaz Ortega Silva Núñez Flores Herrera"),
        Group(7,"João Pedro Bruno Gabriel Tiago André Caio Vítor Luísa Beatriz Marina Ana Lara Fernanda Renata Bruna",
            "Ribeiro Almeida Carvalho Reis Martins Gomes Sousa Nunes Ferreira Oliveira Mendes Lopes Teixeira Andrade Rocha Santos"),
        Group(6,"Mika Oskar Nils Anton Axel Henrik Mikkel Erik Freja Astrid Ingrid Signe Elsa Aino Saga Liv",
            "Lind Holm Lund Berg Larsen Madsen Dahl Nyberg Hansen Eriksen Laine Niemi Koski Salonen Mäkinen Aaltonen"),
        Group(4,"Ren Haru Kaito Yuki Sora Akira Takumi Riku Yui Mio Rin Aoi Hana Mei Nao Emi",
            "Ito Suzuki Sato Mori Kato Arai Nakamura Tanaka Yamamoto Honda Ishii Sakai Hayashi Watanabe Kobayashi Ogawa")
    };
    // One spelling per token so the Latin and Han forms are both unambiguous.
    static readonly string[] surnames="Lin Chen Li Wang Zhang Liu Zhou Xu Zhao Wu Zheng He Yang Huang Sun Luo Zhu Gu Shen Lu Tang Han Song Fang".Split(' ');
    const string han="林陈李王张刘周徐赵吴郑何杨黄孙罗朱顾沈陆唐韩宋方";
    static readonly string[] given="Zhiyuan Zihan Tianyu Yuchen Siyuan Zeyu Mingxuan Yifan Haoran Junjie Chengyu Ziming Anran Yutong Ruoxi Xinyi Shuhan Yining Qingyang Yuxin Ziqing Jiaqi Muyan Yiran".Split(' ');
    static readonly string[] chars="知远 子涵 天宇 雨辰 思远 泽宇 明轩 一帆 浩然 俊杰 承宇 子明 安然 雨桐 若曦 欣怡 书涵 怡宁 清扬 雨欣 子晴 佳琪 沐言 依然".Split(' ');
    internal static (string Name,string Chinese) Pick(int seed,int id,IEnumerable<Professional> archive){
        return Pick(seed,id,archive.SelectMany(p=>new[]{p.Name,p.ChineseName}));
    }
    internal static (string Name,string Chinese) Pick(int seed,int id,IEnumerable<string> existing){
        var used=new HashSet<string>(existing,StringComparer.OrdinalIgnoreCase);
        var rng=new Random(unchecked(seed*1847 ^ id*104729 ^ 0x465241));
        for(int attempt=0;attempt<64;attempt++){
            int draw=rng.Next(100);
            if(draw>=94){
                int f=rng.Next(surnames.Length),g=rng.Next(given.Length);
                string latin=surnames[f]+" "+given[g],chinese=han[f]+chars[g];
                if(!used.Contains(latin) && !used.Contains(chinese))return (latin,chinese);
                continue;
            }
            int index=0;
            while(draw>=pools[index].Weight)draw-=pools[index++].Weight;
            var first=pools[index];
            var last=index<8 && rng.Next(5)==0?pools[rng.Next(8)]:first;
            string name=first.First[rng.Next(first.First.Length)]+" "+last.Last[rng.Next(last.Last.Length)];
            if(!used.Contains(name))return (name,null);
        }
        string fallback="Alex Grant-"+id;
        while(used.Contains(fallback))fallback+="-R";
        return (fallback,null);
    }
}
