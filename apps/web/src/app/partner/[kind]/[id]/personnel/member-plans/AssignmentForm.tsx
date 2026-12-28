"use client";
import {useState} from "react";
import type {MemberPlans} from "@/lib/organizationMemberPlans";
import styles from "../../../organization-product.module.css";
export default function AssignmentForm({data,action,selectedMember}:{data:MemberPlans;action:string;selectedMember?:string}){
 const [chosen,setChosen]=useState<string[]>([]);const [plans,setPlans]=useState<string[]>([]);
 const toggle=(xs:string[],id:string,on:boolean)=>on?[...xs,id]:xs.filter(x=>x!==id);
 const members=selectedMember?data.members.filter(m=>m.id===selectedMember):data.members;
 const count=(selectedMember?members.length:chosen.length)*plans.length;
 return <form action={action} method="post" className={styles.assignmentForm}>
  <div className={styles.assignmentColumns}>
  <section className={styles.assignmentCard}><h3>انتخاب پرسنل</h3>{selectedMember&&members.length===1?<><strong>{members[0].firstName} {members[0].lastName}</strong><input type="hidden" name="member" value={selectedMember}/></>:<div className={styles.assignmentList}>{members.map(m=><label key={m.id}><input type="checkbox" name="member" value={m.id} checked={chosen.includes(m.id)} onChange={e=>setChosen(toggle(chosen,m.id,e.target.checked))}/>{[m.firstName,m.lastName].filter(Boolean).join(" ")||"فرد معرفی‌شده"}</label>)}</div>}</section>
  <section className={styles.assignmentCard}><h3>طرح‌ها و سهم پرداخت سازمان</h3><div className={styles.assignmentList}>{data.plans.map(p=><div key={p.id} className={styles.assignmentPlan}><label><input type="checkbox" name="plan" value={p.id} checked={plans.includes(p.id)} onChange={e=>setPlans(toggle(plans,p.id,e.target.checked))}/><span><strong>{p.title}</strong><small>{p.bankName} · {p.termMonths.toLocaleString("fa-IR")} ماه</small></span></label>{plans.includes(p.id)&&<label>درصد پرداخت سازمان<input type="text" inputMode="decimal" name={"share_"+p.id} required defaultValue="۱۰۰" maxLength={6}/><small>باقیمانده بر عهده فرد است.</small></label>}</div>)}</div></section>
  </div>
  <label className={styles.rosterCheck}><input type="checkbox" name="confirm" value="yes" required/> تخصیص طرح‌ها و سهم‌های انتخاب‌شده را تأیید می‌کنم.</label>
  <button className={styles.rosterPrimary} type="submit" disabled={count<1||count>100}>ثبت {count.toLocaleString("fa-IR")} تخصیص</button>
 </form>;
}
